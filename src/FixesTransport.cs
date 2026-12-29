// SPDX-License-Identifier: GPL-3.0-only
// OpenWT 1.0.2 / GroundCrew cumulative patches. Transfer only. The bundled
// OpenWTFixes.exe must verify the signature and contents using --local.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Wop;

internal static partial class FixesTransport
{
    internal sealed record Asset(string Name, string Label, int Length, string? Hash);
    static readonly Asset[] Files = [
        new("fixes-catalog.json", "补丁清单", 1221, "afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e"),
        new("fixes-catalog.json.sig", "清单签名", 88, "ce5e1ca64f3b6519d1c99dfac741b24039dc6b504dbfecca9706af2789ca827c"),
        new("groundcrew.fixes.v1_0_2.zip", "补丁包", 32132, "3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3")
    ];


    internal sealed record Status(string Stage, int Received, int Total, bool ViaProxy, bool Fallback)
    {
        public TimeSpan Elapsed { get; init; }
        public bool NetworkFailed { get; init; }
    }

    internal static string Normalize(string? root)
    {
        var text = root?.Trim() ?? "";
        if (text.Length == 0) return "";
        // Restrict authority syntax before Uri can normalize slashes, escapes or credentials.
        if (text.Length > 270 || !Regex.IsMatch(text,
            @"\A[Hh][Tt][Tt][Pp][Ss]://(?:[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}(?::443)?/?\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var u) || u.HostNameType != UriHostNameType.Dns ||
            u.Host.Length > 253 || u.IsLoopback || u.Host is "github.com" or "localhost" ||
            u.Host.EndsWith(".localhost", StringComparison.Ordinal) || u.Host.EndsWith(".local", StringComparison.Ordinal))
            throw new InvalidDataException("请选择可信的 HTTPS 加速站根地址，不含路径、账号或参数。");
        return "https://" + u.IdnHost;
    }

    sealed record Limits(int SlowMs, int PollMs, int FirstMs, int ProxyMs, int RetryMs, int ChoiceMs);
    static readonly Limits Normal = new(6000, 200, 45000, 12000, 32000, 60000);

    static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        Proxy = null,
        Credentials = null,
        DefaultProxyCredentials = null,
        PreAuthenticate = false,
        AutomaticDecompression = DecompressionMethods.None,
        ActivityHeadersPropagator = null,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        MaxResponseHeadersLength = 32,
        MaxResponseDrainSize = 0
    };

    internal static Task<Lease> FetchAsync(Release release, Func<Status, CancellationToken, Task<string?>>? onSlow,
        IProgress<Status>? progress, CancellationToken cancellationToken, string? initialProxy = null)
        => Task.Run(() => new Session(Handler, Normal, progress, release).Fetch(onSlow, cancellationToken, initialProxy),
            cancellationToken);

    sealed class NetworkIssue : IOException
    {
        internal NetworkIssue() : base("连接补丁下载站失败或超时，请稍后重试或选择离线附件。") { }
    }

    sealed class Meter(bool proxy, bool fallback, IProgress<Status>? progress, int TotalBytes)
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly object sync = new();
        int received, sampleBytes;
        long last, sampleTime, lastReport;
        string stage = proxy ? "正在连接加速站" : fallback ? "加速站不可用，已回到 GitHub 直连" : "正在连接 GitHub";
        internal Status Snapshot(bool failed = false)
        {
            lock (sync) return new(failed ? "GitHub 直连失败" : stage, received, TotalBytes, proxy, fallback)
            { Elapsed = clock.Elapsed, NetworkFailed = failed };
        }
        internal void Update(CancellationToken ct, string? label = null, int bytes = 0)
        {
            ct.ThrowIfCancellationRequested();
            lock (sync)
            {
                if (label != null) stage = label;
                if (bytes > 0)
                {
                    received += bytes;
                    last = clock.ElapsedMilliseconds;
                    // Do not flood the dispatcher on one-byte body fragments.
                    if (last - lastReport < 100 && received != TotalBytes) return;
                    lastReport = last;
                }
            }
            progress?.Report(Snapshot());
        }
        internal bool Slow(int interval)
        {
            lock (sync)
            {
                long now = clock.ElapsedMilliseconds;
                if (now - last >= interval) return true;
                if (now - sampleTime < interval) return false;
                bool slow = (received - sampleBytes) * 1000L < 1024L * (now - sampleTime);
                sampleBytes = received;
                sampleTime = now;
                return slow;
            }
        }
    }

    static bool Allowed(Uri? target) => target is
    {
        IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true,
        UserInfo: "", Fragment: "", Host: "release-assets.githubusercontent.com" or "objects.githubusercontent.com"
    }
        && Regex.IsMatch(target.OriginalString,
            @"\Ahttps://(?:release-assets|objects)\.githubusercontent\.com(?::443)?/[^#\\\s]+\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static async Task<byte[]> Download(HttpClient client, string version, Asset file, string proxy, Meter meter, CancellationToken ct, int schema)
    {
        var uri = new Uri((proxy == "" ? "" : proxy + "/") + AssetUrl(version, file.Name, schema));
        meter.Update(ct, "正在请求" + file.Label);
        for (int i = 0; i < 5; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
            request.Headers.CacheControl = new() { NoCache = true };
            using var res = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)res.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                var next = res.Headers.Location;
                if (!Allowed(next)) throw new InvalidDataException("补丁下载跳转不受信任。");
                uri = next!;
                continue;
            }
            if ((int)res.StatusCode is 408 or 429 or 500 or 502 or 503 or 504) throw new NetworkIssue();
            if (res.StatusCode != HttpStatusCode.OK)
                throw new InvalidDataException("无法取得补丁附件，HTTP " + (int)res.StatusCode + "。");
            var h = res.Content.Headers;
            if (h.Contains("Content-Encoding") || h.Contains("Content-Range") ||
                (h.Contains("Content-Length") && h.ContentLength != file.Length) ||
                h.ContentType?.MediaType?.ToLowerInvariant() is "text/html" or "application/xhtml+xml")
                throw new InvalidDataException("补丁附件的类型或大小不符。");
            meter.Update(ct, "正在下载" + file.Label);
            using var stream = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            byte[] data = new byte[file.Length];
            int pos = 0;
            while (pos < data.Length)
            {
                int n = await stream.ReadAsync(data.AsMemory(pos, Math.Min(4096, data.Length - pos)), ct).ConfigureAwait(false);
                if (n == 0) throw new InvalidDataException("补丁附件不完整。");
                meter.Update(ct, bytes: n);
                pos += n;
            }
            if (await stream.ReadAsync(new byte[1], ct).ConfigureAwait(false) != 0 ||
                (file.Hash != null && Convert.ToHexStringLower(SHA256.HashData(data)) != file.Hash))
                throw new InvalidDataException("补丁附件与发行记录不符。");
            return data;
        }
        throw new InvalidDataException("补丁下载跳转过多。");
    }

    static void Observe(Task task)
    {
        _ = task.ContinueWith(t => { _ = t.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // Disposing the source immediately after CancelAsync can discard pending
    // callbacks, including the UI's dismiss signal. Release only after dispatch.
    static async Task StopAsync(CancellationTokenSource source)
    {
        try { await source.CancelAsync().ConfigureAwait(false); }
        finally { source.Dispose(); }
    }

    sealed class Session(Func<HttpMessageHandler> create, Limits limits, IProgress<Status>? progress, Release release)
    {
        async Task<byte[][]> ReadAll(string proxy, Meter meter, CancellationToken ct)
        {
            using var client = new HttpClient(create()) { Timeout = Timeout.InfiniteTimeSpan };
            meter.Update(ct);
            var parts = new byte[Files.Length][];
            if (release.Catalog != null) { parts[0] = release.Catalog; parts[1] = release.Signature!; }
            for (int i = release.Catalog == null ? 0 : 2; i < Files.Length; i++)
                parts[i] = await Download(client, release.Version, release.Files[i], proxy, meter, ct, release.Schema).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return parts;
        }

        async Task<byte[][]> Attempt(string proxy, Meter meter, int milliseconds, CancellationToken ct)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(milliseconds);
            try
            {
                var task = ReadAll(proxy, meter, deadline.Token);
                Observe(task);
                return await task.WaitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                throw new NetworkIssue();
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException)
            {
                throw new InvalidDataException("补丁下载响应无效。");
            }
        }

        // The prompt races the whole direct trip, never local verification or installation.
        async Task<(byte[][]? Data, string Proxy)> First(Func<Status, CancellationToken, Task<string?>>? ask,
            CancellationToken ct)
        {
            var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var meter = new Meter(false, false, progress, release.Total);
            var direct = Attempt("", meter, limits.FirstMs, stop.Token);
            Observe(direct);
            try
            {
                if (ask == null) return (await direct.ConfigureAwait(false), "");
                while (!ct.IsCancellationRequested && !direct.IsCompleted && !meter.Slow(limits.SlowMs))
                    await Task.WhenAny(direct, Task.Delay(limits.PollMs, ct)).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                bool failed = false;
                if (direct.IsCompleted)
                {
                    try { return (await direct.ConfigureAwait(false), ""); }
                    catch (NetworkIssue) { failed = true; }
                }
                var prompt = CancellationTokenSource.CreateLinkedTokenSource(ct);
                prompt.CancelAfter(limits.ChoiceMs);
                var token = prompt.Token;
                try
                {
                    var choice = Task.Run(async () =>
                    {
                        token.ThrowIfCancellationRequested();
                        if (direct.IsCompletedSuccessfully) return "";
                        return await ask(meter.Snapshot(failed), token).ConfigureAwait(false);
                    }, token);
                    Observe(choice);
                    if (!failed && await Task.WhenAny(direct, choice).WaitAsync(token).ConfigureAwait(false) == direct)
                    {
                        try { return (await direct.ConfigureAwait(false), ""); }
                        catch (NetworkIssue) { failed = true; }
                    }
                    var decision = await choice.WaitAsync(token).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (direct.IsCompletedSuccessfully) return (await direct.ConfigureAwait(false), "");
                    if (decision == null) throw new OperationCanceledException("已取消下载。", ct);
                    string route = Normalize(decision);
                    if (route.Length == 0 && !failed) return (await direct.ConfigureAwait(false), "");
                    return (null, route);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested && prompt.IsCancellationRequested)
                {
                    throw new IOException("选择下载线路超时，请重新检查补丁。");
                }
                finally { Observe(StopAsync(prompt)); }
            }
            finally { Observe(StopAsync(stop)); }
        }

        internal async Task<Lease> Fetch(Func<Status, CancellationToken, Task<string?>>? ask,
            CancellationToken ct, string? initial)
        {
            ct.ThrowIfCancellationRequested();
            var proxy = Normalize(initial);
            byte[][]? parts = null;
            bool fallback = false;
            if (proxy.Length == 0) (parts, proxy) = await First(ask, ct).ConfigureAwait(false);
            if (parts == null && proxy.Length > 0)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    parts = await Attempt(proxy, new Meter(true, false, progress, release.Total), limits.ProxyMs, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is NetworkIssue or InvalidDataException)
                {
                    ct.ThrowIfCancellationRequested();
                    fallback = true;
                    proxy = "";
                }
            }
            if (parts == null)
            {
                ct.ThrowIfCancellationRequested();
                parts = await Attempt("", new Meter(false, fallback, progress, release.Total), limits.RetryMs, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            try { return new Lease(parts, proxy.Length > 0, fallback, ct); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                throw new IOException("无法保存补丁临时文件，请检查本机目录权限与可用空间。");
            }
        }
    }

    // No directory exists until all bytes have arrived. Never accept a caller-supplied
    // staging path. Hold read locks through check, preview and explicit confirmation.
    internal sealed class Lease : IDisposable
    {
        public string Folder { get; }
        public bool ViaProxy { get; }
        public bool Fallback { get; }
        readonly FileStream?[] held = new FileStream?[Files.Length];
        int disposed;

        internal Lease(byte[][] parts, bool viaProxy, bool fallback, CancellationToken ct)
        {
            ViaProxy = viaProxy;
            Fallback = fallback;
            var parent = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            for (var p = parent; p != null; p = p.Parent)
                if ((p.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
            Folder = Path.Combine(parent.FullName, "GroundCrew-Fixes-" + Guid.NewGuid().ToString("N"));
            using var identity = WindowsIdentity.GetCurrent();
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(identity.User ?? throw new IOException(),
                FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            var directory = new DirectoryInfo(Folder);
            if (directory.Exists) throw new IOException();
            directory.Create(acl);
            try
            {
                for (int i = 0; i < Files.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    string path = Path.Combine(Folder, Files[i].Name);
                    using (var dest = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        dest.Write(parts[i]);
                    var input = held[i] = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (input.Length != parts[i].Length || !SHA256.HashData(input).AsSpan().SequenceEqual(SHA256.HashData(parts[i])))
                        throw new IOException();
                }
                ct.ThrowIfCancellationRequested();
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            foreach (var stream in held) stream?.Dispose();
            try
            {
                if ((File.GetAttributes(Folder) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var file in Files) File.Delete(Path.Combine(Folder, file.Name));
                Directory.Delete(Folder, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
