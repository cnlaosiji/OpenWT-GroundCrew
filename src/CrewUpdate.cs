using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Wop;

sealed record Envelope(byte[] Raw, byte[] Signature, string Channel)
{
    public CrewRelease Read()
    {
        Require(Channel is "stable" or "beta", "更新通道无效");
        Require(CrewUpdate.Bound, "未绑定发行公钥，已禁用在线更新");
        return CrewRelease.Verify(CrewUpdate.Key, Raw, Signature, Channel, CrewUpdate.IsBeta && Channel == "stable" ? "0.0.0" : CrewUpdate.Current);
    }
}

static class CrewUpdate
{
#if GROUND_BETA
    public static bool IsBeta => true;
#else
    public static bool IsBeta => false;
#endif
    internal sealed class NoBetaException() : IOException("暂无测试版");
    public static bool CanInstall(CrewRelease item) => item.Channel switch
    {
        "stable" => IsBeta || new Version(item.Version) > new Version(Current),
        "beta" => IsBeta ? new Version(item.Version) > new Version(Current) : new Version(item.Version) >= new Version(Current),
        _ => false
    };
    internal static void VerifyInstall(CrewRelease item, Stream file)
    {
        Require(CanInstall(item), "同通道仅允许升级");
        item.VerifyContent(file);
    }
    public static string RollbackVersion => CrewRecovery.Version;
    public static Task ArmRollback() => Task.Run(CrewRecovery.Arm);
    public static readonly string Current = typeof(CrewUpdate).Assembly.GetName().Version!.ToString(3);
    public static string Title => "OpenWT 地勤站   ·   v" + Current;
    public static string Executable => Environment.ProcessPath!;
#if STATION_ISOLATED
    public static readonly string Key="";
    public static string Home=>Path.Combine(AppContext.BaseDirectory,"isolated-profile");
    public const string Gate=@"Local\GroundCrew.Station.Isolated.070";
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
#elif CATALOG_TEST
    public static readonly string Key="";
    public static string Home=>Path.Combine(AppContext.BaseDirectory,"isolated-profile");
    public const string Gate=@"Local\GroundCrew.Catalog.Lab";
    static readonly HttpClient Client=new(new CatalogLab());
#elif GROUND_LAB
    public static readonly string Key=Resource("groundcrew.lab.pem");
    public static string Home=>Path.Combine(Path.GetDirectoryName(Executable)!,"test-profile");
    public const string Gate=@"Local\OpenWT.GroundCrew.Integration.V1";
    static readonly HttpClient Client=new(new LabSource());
#else
    // Production trust is compiled into the launcher. Never load a key from settings, CLI or a release.
#if GROUND_BOUND
    public static readonly string Key=PinnedTrust.Key;
#else
    public static readonly string Key = "";
#endif
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WOPLauncher");
    public const string Gate = @"Local\WopLauncher.V1";
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
#endif
    public static bool Bound => Key.Length != 0;
    public static string Status => Path.Combine(Home, "groundcrew-result.json");
    public static string Last()
    {
        try { return Parse<JsonObject>(TextFile(Status, 8192)).Str("message"); }
        catch { return ""; }
    }
    internal static bool AllowedRedirect(Uri u) => u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && u.Fragment == "" &&
        u.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
    // The latest asset can first resolve to its tagged path on the same GitHub repo.
    internal static bool TaggedIndex(string original, Uri target)
    {
        string? repo = original == CrewRelease.Index("stable") || original == CrewRelease.Index("stable") + ".sig"
            ? CrewRelease.Repo : original == SignedIndex.Url || original == SignedIndex.Url + ".sig" ? SignedIndex.Repo : null;
        if (repo == null) return false;
        string prefix = repo + "/releases/download/";
        if (!target.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var tail = target.AbsoluteUri[prefix.Length..].Split('/');
        return tail.Length == 2 && tail[1] == original[(original.LastIndexOf('/') + 1)..] &&
            System.Text.RegularExpressions.Regex.IsMatch(tail[0], @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,127}\z");
    }
    internal static async Task<HttpResponseMessage> Open(string url, long offset, CancellationToken ct)
    {
        var u = new Uri(url);
        for (int i = 0; i < 5; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, u);
            request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + Current);
            request.Headers.CacheControl = new() { NoCache = true };
            if (offset > 0) request.Headers.Range = new RangeHeaderValue(offset, null);
            var res = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (res.StatusCode is HttpStatusCode.OK or HttpStatusCode.PartialContent) return res;
            using (res)
            {
                if ((int)res.StatusCode is 301 or 302 or 303 or 307 or 308 && res.Headers.Location != null)
                {
                    u = new Uri(u, res.Headers.Location);
                    Require(AllowedRedirect(u) || (i == 0 && TaggedIndex(url, u)), "拒绝未授权的下载跳转"); continue;
                }
                throw new HttpRequestException("GitHub 返回 " + (int)res.StatusCode + "，请稍后重试", null, res.StatusCode);
            }
        }
        throw new IOException("重定向次数过多");
    }
    internal static async Task<byte[]> Fetch(string url, int cap, CancellationToken ct)
    {
        using var res = await Open(url, 0, ct).ConfigureAwait(false);
        Require(res.StatusCode == HttpStatusCode.OK && res.Content.Headers.ContentLength is null or >= 1 &&
            (res.Content.Headers.ContentLength ?? 0) <= cap, "更新清单响应异常");
        await res.Content.LoadIntoBufferAsync(cap, ct).ConfigureAwait(false);
        return await res.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }
    public static Task<Envelope> Check(string channel, CancellationToken ct)=>GithubRequests.Share("self-"+channel,null,ct,token=>CheckOne(channel,token));
    static async Task<Envelope> CheckOne(string channel,CancellationToken ct)
    {
        Require(Bound, "尚未绑定发行公钥，在线更新已锁定。离线功能可正常使用。");
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct); t.CancelAfter(TimeSpan.FromSeconds(25));
        Require(channel is "stable" or "beta", "更新通道无效");
        var url = CrewRelease.Index(channel);
        byte[] raw;
        try { raw = await Fetch(url, CrewRelease.MaxJson, t.Token).ConfigureAwait(false); }
        catch (HttpRequestException e) when (channel == "beta" && e.StatusCode == HttpStatusCode.NotFound)
        { throw new NoBetaException(); }
        var envelope = new Envelope(raw,
            await Fetch(url + ".sig", 90, t.Token).ConfigureAwait(false), channel);
        _ = envelope.Read();
        return envelope;
    }
    public static FileStream Temp()
    {
        Directory.CreateDirectory(Home);
        return new FileStream(Inside(Home, "crew-" + Guid.NewGuid().ToString("N") + ".part"), FileMode.CreateNew,
             FileAccess.ReadWrite, FileShare.None, 131072, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    }
    public static async Task Download(Envelope envelope, FileStream partial, Action<long> progress, CancellationToken ct)
    {
        var item = envelope.Read();
        Require(CanInstall(item), "同通道仅允许升级");
        if (partial.Length >= item.Size) partial.SetLength(0);
        long offset = partial.Length;
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(TimeSpan.FromSeconds(45));
        using var res = await (item.Channel == "beta" ? Open(item.Url, offset, t.Token)
            : DownloadRoute.Asset(item.Url, offset, item.Size, t.Token, Open)).ConfigureAwait(false);
        if (res.StatusCode == HttpStatusCode.OK) offset = 0;
        else
        {
            var range = res.Content.Headers.ContentRange;
            Require(range?.Unit == "bytes" && range.From == offset && range.To == item.Size - 1 && range.Length == item.Size, "续传范围错误");
        }
        Require(res.Content.Headers.ContentEncoding.Count == 0 && (res.Content.Headers.ContentLength ?? (item.Size - offset)) == item.Size - offset, "附件长度不符");
        partial.SetLength(offset);
        partial.Position = offset;
        using var input = await res.Content.ReadAsStreamAsync(t.Token).ConfigureAwait(false);
        byte[] buffer = new byte[131072]; long last = -1;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            t.CancelAfter(TimeSpan.FromSeconds(45));
            int n = await input.ReadAsync(buffer, t.Token).ConfigureAwait(false);
            if (n == 0) break;
            Require(partial.Position + n <= item.Size, "附件过长");
            await partial.WriteAsync(buffer.AsMemory(0, n), CancellationToken.None).ConfigureAwait(false);
            long p = partial.Position * 100 / item.Size;
            if (p != last) { progress(partial.Position); last = p; }
        }
        ct.ThrowIfCancellationRequested();
        Require(partial.Length == item.Size, "传输中断，请重试");
        try { VerifyInstall(item, partial); }
        catch { partial.SetLength(0); throw; }
    }
}
