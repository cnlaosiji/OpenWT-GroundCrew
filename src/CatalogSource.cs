using System.Net;
using System.Net.Http;
namespace Wop;

sealed class CatalogSource(string cache)
{
    sealed record Snapshot(byte[] Raw,byte[] Signature);
    // A reverified snapshot can only classify installed IDs. It cannot authorize
    // an install or claim there is an update after reconnect or failed refresh.
    Offer[]? known;
    public Offer[] PatchLabels{
        get{
            if(Index!=null)return Index.Mods.Where(m=>m.VersionPatch).ToArray();
            if(known!=null)return known;
            try{
                if(Bound&&File.Exists(cache)){
                    var doc=Parse<Snapshot>(TextFile(cache,120000));
                    var saved=SignedIndex.Verify(Key,doc.Raw,doc.Signature);
                    return known=saved.Mods.Where(m=>m.VersionPatch).ToArray();
                }
            }catch{ /* stale key or untrusted cache */ }
            return known=[];
        }
    }
#if CATALOG_BOUND
    public static readonly string Key=CatalogTrust.Key;
#else
    public static readonly string Key = "";
#endif
    public static bool Bound => Key.Length > 0;
    public SignedIndex? Index { get; private set; }
    public string? Folder { get; private set; }
    public string CheckedAt { get; private set; } = "";
    byte[]? raw, signature;
    public void Recheck()
    {
        Require(raw != null && signature != null && Index != null, "请先校验目录");
        CrewRelease.VerifySignature(Key, raw!, signature!);
    }
    static async Task<Stream> Read(string url, string? folder, string file, long cap, CancellationToken ct, bool verifiedAsset = false)
    {

        if (folder != null)
        {
            var path = Inside(folder, file);
            Require(File.Exists(path), "离线目录缺少 " + file);
            Require(new FileInfo(path).Length <= cap, "离线文件过大 " + file);
            return File.OpenRead(path);
        }
        var response = verifiedAsset
            ? await DownloadRoute.Asset(url, 0, cap, ct, CrewUpdate.Open)
            : await CrewUpdate.Open(url, 0, ct);
        try
        {
            Require(response.StatusCode == HttpStatusCode.OK && (response.Content.Headers.ContentLength ?? 0) <= cap && response.Content.Headers.ContentEncoding.Count == 0, "下载长度或格式错误 " + file);
            return await response.Content.ReadAsStreamAsync(ct);
        }
        catch { response.Dispose(); throw; }
    }
    static async Task<byte[]> Header(string? folder, string suffix, int cap, CancellationToken ct)
    {
        using var data = await Read(SignedIndex.Url + suffix, folder, "catalog.json" + suffix, cap, ct);
        byte[] bytes = new byte[cap + 1];
        int n = await data.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        Require(n <= cap, "目录或签名过大");
        return bytes[..n];
    }
    public string CheckState { get; private set; } = "idle";
    public string Status { get; private set; } = "尚未检查补丁";
    public async Task Load(string? folder, Action<string, int> progress, CancellationToken ct)
    {
        Index=null;Folder=null;CheckedAt="";raw=signature=null;
        CheckState="checking";Status="正在检查补丁目录";
        var stage="key";
        try
        {
            Require(Bound, "未绑定目录公钥");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(40));
            stage="index";
            progress(Status, 5);
            var bytes = await Header(folder, "", CrewRelease.MaxJson, timeout.Token);
            stage="signature";
            progress("读取目录签名", 45);
            var sig = await Header(folder, ".sig", 90, timeout.Token);
            progress("核对签名和附件来源", 85);
            var result = SignedIndex.Verify(Key, bytes, sig, () => stage="format");
            timeout.Token.ThrowIfCancellationRequested();
            stage="cache";
            Atomic(cache,new Snapshot(bytes,sig));known=null;
            raw = bytes; signature = sig; Index = result; Folder = folder; CheckedAt = DateTime.Now.ToString("MM-dd HH:mm");
            CheckState=folder==null?"online":"offline";
            Status=folder==null?"在线目录已验签":"离线目录已验签";
            progress(Status, 100);
        }
        catch(Exception e)
        {
            Index=null;Folder=null;CheckedAt="";raw=signature=null;
            (CheckState,Status) = e switch {
                OperationCanceledException when ct.IsCancellationRequested => ("cancelled","已取消检查"),
                OperationCanceledException => ("timeout","检查超时，请重试"),
                HttpRequestException {StatusCode:HttpStatusCode.NotFound} when stage=="index" => ("missing","暂未找到已发布的补丁目录"),
                HttpRequestException {StatusCode:HttpStatusCode.NotFound} => ("signature","未找到目录签名"),
                HttpRequestException {StatusCode:{} code} => ("http","GitHub 返回 "+(int)code+"，请稍后重试"),
                HttpRequestException => ("network","网络请求失败，请重试"),
                _ when stage=="key" => ("key","未绑定目录公钥"),
                _ when stage=="cache" => ("cache","无法保存已验签目录"),
                _ when stage=="format" => ("invalid","目录格式或附件来源异常"),
                IOException when folder==null => ("network","读取目录失败，请重试"),
                _ when stage=="signature" => ("signature","目录签名缺失或验证失败"),
                _ when folder!=null => ("local","离线目录缺失或无效"),
                _ => ("invalid","目录响应异常")
            };
            throw;
        }
    }
    public async Task Copy(Offer[] batch, PrivateStage stage, Action<string, int> progress, CancellationToken ct)
    {
        Recheck();
        var assets = batch.SelectMany(m => m.Assets()).ToArray();
        long total = assets.Sum(f => f.Size), done = 0;
        Require(total <= 2L * 1024 * 1024 * 1024, "请缩小本次批量下载范围");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        byte[] buf = new byte[131072]; int last = -1;
        foreach (var a in assets)
        {
            string dest = stage.PathFor(a.File);
            timeout.CancelAfter(TimeSpan.FromSeconds(55));
            using var input = await Read(a.Url, Folder, a.File, a.Size, timeout.Token, verifiedAsset: true);
            using (var output = File.Open(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int n;
                while ((n = await input.ReadAsync(buf, timeout.Token)) > 0)
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(55));
                    Require(output.Position + n <= a.Size, "附件超出声明大小 " + a.File);
                    await output.WriteAsync(buf.AsMemory(0, n), timeout.Token);
                    done += n; int percent = (int)(100 * done / total);
                    if (percent != last) { progress((Folder == null ? "下载 " : "读取 ") + a.File, percent); last = percent; }
                }
            }
            await Task.Run(() => SignedIndex.VerifyFile(dest, a), ct);
        }
        ct.ThrowIfCancellationRequested();
    }
}
