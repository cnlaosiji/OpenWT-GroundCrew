// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;
namespace Wop;

// Independent authenticated pointer for a manual browser download only.
internal static class LauncherMirror
{
    internal const string Host = "pan.quark.cn";
    const string Raw = "https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew/main/downloads/launcher.json";
    const string Contents = "https://api.github.com/repos/cnlaosiji/OpenWT-GroundCrew/contents/downloads/launcher.json?ref=main";
    const int Limit = 8192;
    static readonly HttpClient Direct = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        Proxy = null,
        UseCookies = false,
        Credentials = null,
        AutomaticDecompression = DecompressionMethods.None,
        ActivityHeadersPropagator = null,
        MaxResponseHeadersLength = 32,
        ConnectTimeout = TimeSpan.FromSeconds(6)
    });
    static void Check(bool ok)
    {
        if (!ok) throw new InvalidDataException("网盘链接未通过验证。");
    }
    static JsonElement Object(byte[] raw, params string[] names)
    {
        Check(raw.Length is > 0 and <= Limit && !raw.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 2 });
        var root = doc.RootElement;
        Check(root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == names.Length &&
            names.All(n => root.TryGetProperty(n, out _)));
        return root.Clone();
    }
    static byte[] Canonical(string value)
    {
        var bytes = Convert.FromBase64String(value);
        Check(bytes.Length > 0 && Convert.ToBase64String(bytes) == value);
        return bytes;
    }
    internal static string Parse(byte[] raw)
    {
        try
        {
            Check(CrewUpdate.Bound);
            var envelope = Object(raw, "payload", "signature");
            var bytes = Canonical(envelope.GetProperty("payload").GetString() ?? "");
            var sig = envelope.GetProperty("signature").GetString() ?? "";
            Check(Canonical(sig).Length == 64);
            CrewRelease.VerifySignature(CrewUpdate.Key, bytes, Encoding.ASCII.GetBytes(sig));
            var p = Object(bytes, "schema", "product", "kind", "provider", "url");
            Check(p.GetProperty("schema").GetRawText() == "1" &&
                p.GetProperty("product").GetString() == "OpenWT-GroundCrew" &&
                p.GetProperty("kind").GetString() == "launcher-mirror" &&
                p.GetProperty("provider").GetString() == "quark");
            var url = p.GetProperty("url").GetString() ?? "";
            Check(Regex.IsMatch(url, @"\Ahttps://pan\.quark\.cn/s/[A-Za-z0-9]+\?pwd=[A-Za-z0-9]{4}\z",
                RegexOptions.CultureInvariant | RegexOptions.NonBacktracking));
            return url;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or
            InvalidDataException or ArgumentException or CryptographicException)
        {
            // Never propagate input, parser diagnostics or a query string.
            throw new InvalidDataException("网盘链接未通过验证。");
        }
    }

    static async Task<byte[]> Read(HttpClient client, string endpoint, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
        req.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        if (endpoint == Contents) req.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
        using var res = endpoint==Contents ? await GithubRequests.Send(client,req,ct).ConfigureAwait(false) : await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        Check(res.RequestMessage?.RequestUri?.AbsoluteUri == endpoint && (int)res.StatusCode is not (>= 300 and < 400));
        if (res.StatusCode != HttpStatusCode.OK) throw new IOException("无法访问网盘清单。");
        Check(res.Content.Headers.ContentEncoding.Count == 0 && res.Content.Headers.ContentLength is null or (> 0 and <= Limit));
        await using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[Limit + 1];
        var n = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct).ConfigureAwait(false);
        Check(n is > 0 and <= Limit && (res.Content.Headers.ContentLength ?? n) == n);
        return buffer[..n];
    }

    internal static Task<string> Load(CancellationToken ct, HttpClient? transport = null) => GithubRequests.Share("launcher-mirror",transport,ct,token=>LoadOne(token,transport));
    static async Task<string> LoadOne(CancellationToken ct, HttpClient? transport)
    {
        Check(CrewUpdate.Bound);
        foreach (var endpoint in new[] { Raw, Contents })
        {
            ct.ThrowIfCancellationRequested();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                var bytes = await Read(transport ?? Direct, endpoint, deadline.Token).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return Parse(bytes);
            }
            catch (GithubRequests.Unavailable) { throw; }
            catch (InvalidDataException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
            }
        }
        throw new IOException("暂时无法获取网盘链接。");
    }
}

sealed class MirrorSession
{
    CancellationTokenSource? pending;
    string? request, key, url;
    bool details;
    public void Reset()
    {
        var source = pending;
        pending = null; request = key = url = null; details = false;
        source?.Cancel();
    }
    public async Task Handle(Command c, Action<object> send, Action<string> browser, Action<string> clipboard)
    {
        if (c.Id == null || c.On || !Regex.IsMatch(c.Id, @"\A[0-9]{1,15}\z")) return;
        void Reply(string state, string message = "")
        {
            key = state is "ready" or "options" ? Guid.NewGuid().ToString("N") : null;
            send(new { type = "crew-mirror", id = request, state, key, host = details ? LauncherMirror.Host : null, message });
        }
        if (c.Action == "gc-mirror-fetch" && c.Value == null)
        {
            Reset(); request = c.Id;
            using var job = new CancellationTokenSource();
            pending = job;
            try
            {
                var link = await LauncherMirror.Load(job.Token);
                if (pending != job || job.IsCancellationRequested) return;
                url = link; Reply("ready");
            }
            catch (Exception ex)
            {
                if (pending == job && !job.IsCancellationRequested)
                    Reply("error", ex is GithubRequests.Unavailable ? ex.Message : ex is InvalidDataException ? "链接未通过验证" : "暂时无法获取链接");
            }
            finally { if (pending == job) pending = null; }
            return;
        }
        if (request != c.Id) return;
        if (c.Action == "gc-mirror-close") { Reset(); return; }
        if (url == null || key == null || c.Value != key) return;
        if (c.Action == "gc-mirror-details" && !details) { details = true; Reply("options"); return; }
        if (!details) return;
        if (c.Action == "gc-mirror-back") { details = false; Reply("ready"); return; }
        if (c.Action is not ("gc-mirror-open" or "gc-mirror-copy")) return;
        bool copy = c.Action == "gc-mirror-copy";
        key = null; details = false;
        try
        {
            if (copy) clipboard(url); else browser(url);
        }
        catch { Reply("ready", copy ? "复制失败，请重试" : "打开失败，请重试"); return; }
        Reply("ready", copy ? "链接已复制" : "已请求打开浏览器");
    }
}

sealed partial class Shell
{
    readonly MirrorSession mirror = new();
    async Task MirrorAction(Command c)
    {
#if !STATION_ISOLATED && !CATALOG_TEST && !GROUND_LAB
        if (health || smokeResult != null || !IsLoaded) return;
        if (c.Action != "gc-mirror-close" && (writing || busy || phase == "arming")) return;
        await mirror.Handle(c, Send, url =>
        {
            using var started = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }, System.Windows.Clipboard.SetText);
#else
        Send(new{type="crew-mirror",id=c.Id,state="error",message="隔离版不联网"});
        await Task.CompletedTask;
#endif
    }
}
