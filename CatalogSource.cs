using System.Net;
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
    static async Task<Stream> Read(string url, string? folder, string file, long cap, CancellationToken ct)
    {

        if (folder != null)
        {
            var path = Inside(folder, file);
            Require(File.Exists(path), "离线目录缺少 " + file);
            Require(new FileInfo(path).Length <= cap, "离线文件过大 " + file);
            return File.OpenRead(path);
        }
        var response = await CrewUpdate.Open(url, 0, ct);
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
    public async Task Load(string? folder, Action<string, int> progress, CancellationToken ct)
    {
        Require(Bound, "本地构建未绑定模组目录公钥。请使用受信任的地勤站版本。");
        Index=null;Folder=null;CheckedAt="";raw=signature=null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(40));
        progress("读取模组目录", 5);
        var bytes = await Header(folder, "", CrewRelease.MaxJson, timeout.Token);
        progress("读取目录签名", 45);
        var sig = await Header(folder, ".sig", 90, timeout.Token);
        progress("核对签名和附件来源", 85);
        var result = SignedIndex.Verify(Key, bytes, sig);
        Atomic(cache,new Snapshot(bytes,sig));known=null;
        raw = bytes; signature = sig; Index = result; Folder = folder; CheckedAt = DateTime.Now.ToString("MM-dd HH:mm");
        progress("目录已验证", 100);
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
            using var input = await Read(a.Url, Folder, a.File, a.Size, timeout.Token);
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
