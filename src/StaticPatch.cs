// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;
namespace Wop;

internal static partial class FixesTransport
{
    internal const string LatestAddress = "https://raw.githubusercontent.com/" + Project + "/main/fixes/1.0.2/latest.json";
    internal const string LatestV2Address = "https://raw.githubusercontent.com/" + Project + "/main/fixes/1.0.2/latest-v2.json";
    internal sealed class LauncherRequired(string message) : IOException(message);
    internal static string BaselineCatalog => Files[0].Hash!;
    internal static readonly string[] V1Targets = ["backend/maps.py", "core/reactive_gui.py"];
    static readonly Lazy<HashSet<string>> AllowedTargets = new(() =>
    {
        var table = Resource("groundcrew.fixes.targets");
        var nodes = JsonSerializer.Deserialize<Dictionary<string, string>>(table)!;
        Require(nodes.Count > 0 && nodes.All(n => Sha(n.Value) && Regex.IsMatch(n.Key, @"\A(?:backend|core)/(?:[a-z0-9_]+/)*[a-z0-9_]+\.py\z")), "内置补丁文件清单无效。");
        return new HashSet<string>(nodes.Keys, StringComparer.Ordinal);
    });
    internal static string[] ApprovedNames => AllowedTargets.Value.ToArray();
    internal static void ValidateTargets(string[] names, int schema)
    {
        Require(schema is 1 or 2 && names.Length is >= 1 and <= 32 &&
            names.All(AllowedTargets.Value.Contains) &&
            names.SequenceEqual(names.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal), StringComparer.Ordinal) &&
            (schema == 2 || names.SequenceEqual(V1Targets)), "补丁文件不在允许范围内，或清单顺序有误。");
    }
    const string Composer = "core/session_composer.py";
    static readonly Lazy<JsonObject> Bridge = new(() => Parse<JsonObject>(Resource("groundcrew.fixes.bridge")));
    internal static bool IsBridge(string? digest) => digest != null && Bridge.Value.Any(p => p.Value.Str("after") == digest);
    static string CheckDelta(string path, Release release)
    {
        if (release.Schema != 2) return "";
        using var z = ZipFile.OpenRead(path);
        Require(z.Entries.Count == 3, "补丁 ZIP 文件数量不符。");
        ZipCheck(z, 3 * (512 * 1024 - 1));
        var names = new HashSet<string>(new[] { "delta.json", "fixes.json", "FIXES.md" }, StringComparer.Ordinal);
        foreach (var e in z.Entries)
            Require(names.Remove(e.FullName) && !e.IsEncrypted && e.Length is > 0 and < 524288, "补丁 ZIP 文件无效。");
        var entry = z.GetEntry("delta.json")!;
        using var stream = entry.Open();
        byte[] bytes = new byte[entry.Length];
        stream.ReadExactly(bytes);
        Require(stream.ReadByte() == -1, "差分长度不符。");
        using var doc = JsonDocument.Parse(bytes, Strict);
        var root = doc.RootElement;
        Shape(root, "schema", "before", "changes");
        var changes = root.GetProperty("changes");
        Require(root.GetProperty("schema").GetInt32() == 2 && changes.EnumerateObject().Select(p => p.Name).OrderBy(p => p, StringComparer.Ordinal).SequenceEqual(release.Targets),
            "补丁文件列表与差分不一致。");
        string mode = changes.TryGetProperty("core/mode_gui.py", out var component) ? Field(component, "after") : "";
        Require(mode == "" || Sha(mode), "界面组件摘要格式无效。");
        if (!release.Targets.Contains(Composer)) return mode;
        var before = root.GetProperty("before");
        var stock = Bridge.Value["stock"]!;
        var actual = JsonNode.Parse(changes.GetProperty(Composer).GetRawText(), null, Strict);
        Require(Field(before, Composer) == stock.Str("before") && JsonNode.DeepEquals(actual, stock), "会话桥接与核准的两处改动不符。");
        return mode;
    }
    internal static Release LocalRelease(string dir)
    {
        var raw = CrewRelease.Bounded(Inside(dir, Files[0].Name), 65536);
        var sig = CrewRelease.Bounded(Inside(dir, Files[1].Name), 88);
        Require(sig.Length == 88 && sig.All(b => b < 128), "签名格式异常。");
        var release = Signed(JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, catalog = raw, signature = Encoding.ASCII.GetString(sig) }));
        var zip = Inside(dir, Files[2].Name);
        Require(new FileInfo(zip).Length == release.Files[2].Length && Hash(zip) == release.Files[2].Hash, "补丁包与签名目录不一致。");
        try { release = release with { ModeHash = CheckDelta(zip, release) }; } catch (Exception e) when (e is KeyNotFoundException or JsonException or InvalidOperationException or FormatException) { throw new InvalidDataException("补丁差分格式无效。"); }
        return release;
    }
    static void Minimum(string minimum)
    {
        Require(ValidVersion(minimum) && Compare(minimum, "0.6.9") >= 0, "启动器最低版本格式无效。");
        if (Compare(minimum, CrewUpdate.Current) > 0)
            throw new LauncherRequired("此补丁需要 v" + minimum + " 或更高版本，请点击「地勤站更新」。");
    }
    const int EnvelopeLimit = 96 * 1024;
    internal sealed record Latest(Release Release, bool Cached, long CheckedUtc);
    static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false, MaxDepth = 12 };
    static string CacheFile => Inside(CrewUpdate.Home, "fixes-latest-102-p2.json");
    static void Shape(JsonElement obj, params string[] fields)
    {
        Require(obj.ValueKind == JsonValueKind.Object && obj.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal).SetEquals(fields), "补丁目录字段异常。");
    }
    static string Field(JsonElement obj, string key) => obj.GetProperty(key).GetString() ?? throw new InvalidDataException("补丁目录缺少 " + key);
    static byte[] Decode(string value, int cap)
    {
        var bytes = Convert.FromBase64String(value);
        Require(bytes.Length > 0 && bytes.Length <= cap && Convert.ToBase64String(bytes) == value, "补丁目录编码错误。");
        return bytes;
    }

    // This parser enforces the tool's signed catalog contract before any ZIP is requested.
    // The pinned local client verifies everything again, including the payload.
    internal static Release Signed(byte[] body, int expectedSchema = 0)
    {
        try
        {
            Require(body.Length is > 0 and <= EnvelopeLimit && CatalogSource.Bound, "补丁目录为空、过大或未绑定公钥。");
            using var envelope = JsonDocument.Parse(body, Strict);
            var obj = envelope.RootElement;
            Shape(obj, "schema", "catalog", "signature");
            Require(obj.GetProperty("schema").GetInt32() == 1, "不支持此补丁索引。");
            byte[] raw = Decode(Field(obj, "catalog"), 65536);
            string text = Field(obj, "signature");
            Require(text.Length == 88 && text.All(char.IsAscii), "补丁签名格式无效。");
            byte[] sig = Encoding.ASCII.GetBytes(text);
            try { CrewRelease.VerifySignature(CatalogSource.Key, raw, sig); }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException or FormatException or ArgumentException)
            {
                throw new InvalidDataException("补丁目录签名验证失败，已停止。");
            }
            using var doc = JsonDocument.Parse(raw, Strict);
            var d = doc.RootElement;
            int schema = d.GetProperty("schema").GetInt32();
            Require(schema is 1 or 2, "不支持此补丁格式，请点击「地勤站更新」。");
            Require(expectedSchema == 0 || schema == expectedSchema, "签名目录与更新入口的协议不符。");
            string[] fields = ["schema", "product", "id", "version", "openwtVersion", "buildId", "category", "cumulative", "includes", "notes", "package", "members"];
            Shape(d, schema == 2 ? [.. fields, "minLauncherVersion", "targets"] : fields);
            string version = Field(d, "version"), notes = Field(d, "notes");
            Require(Field(d, "product") == "OpenWT-GroundCrew-Fixes" && Field(d, "id") == Station.CumulativeId &&
                Field(d, "openwtVersion") == "1.0.2" && Field(d, "buildId") == Standalone.Target &&
                Field(d, "category") == "版本补丁" && d.GetProperty("cumulative").GetBoolean() && ValidVersion(version) &&
                (schema == 1 || Compare(version, "0.1.3") >= 0), "补丁版本、类型或目标构建不匹配。");
            string minimum = schema == 2 ? Field(d, "minLauncherVersion") : "";
            if (schema == 2) Minimum(minimum);
            string[] targets = schema == 2 ? d.GetProperty("targets").EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : V1Targets;
            ValidateTargets(targets, schema);
            var includes = d.GetProperty("includes").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
            Require(includes.Length is >= 2 and <= 256 && includes.Distinct().Count() == includes.Length &&
                includes.Contains("GC102-001") && includes.Contains("GC102-002") && includes.All(i => Regex.IsMatch(i, @"\AGC102-[0-9]{3,5}\z")) &&
                !string.IsNullOrWhiteSpace(notes) && notes.Length <= 4096 && !notes.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')), "累积修复列表或说明无效。");
            Require(!targets.Contains(Composer) || (targets.Contains("core/reactive_gui.py") && includes.Contains("GC102-014")), "会话桥接缺少配套修复。");
            var members = d.GetProperty("members");
            Shape(members, "delta.json", "fixes.json", "FIXES.md");
            Require(members.EnumerateObject().All(p => Sha(p.Value.GetString())), "补丁成员摘要无效。");
            var package = d.GetProperty("package");
            Shape(package, "file", "url", "size", "sha256");
            string name = Field(package, "file"), hash = Field(package, "sha256");
            int length = package.GetProperty("size").GetInt32();
            Require(name == Files[2].Name && Field(package, "url") == AssetUrl(version, name, schema) && Sha(hash), "补丁地址或摘要不匹配。");
            Limit(name, length);
            Asset[] assets = [
                Files[0] with {Length=raw.Length,Hash=Convert.ToHexStringLower(SHA256.HashData(raw))},
                Files[1] with {Length=sig.Length,Hash=Convert.ToHexStringLower(SHA256.HashData(sig))},
                Files[2] with {Length=length,Hash=hash}];
            if (version == Fixes.Version) Require(assets.SequenceEqual(Files), "补丁与内置基线不一致。");
            return new(version, assets, raw, sig, schema) { Targets = targets, Minimum = minimum, Includes = includes, Notes = notes };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            throw new InvalidDataException("补丁目录格式无效，已停止。");
        }
    }
    // 0.6.8's v1-only cache must never satisfy a 0.6.9 protocol probe.
    static Latest? ReadSaved(bool allowExpired = false)
    {
        try
        {
            using var doc = JsonDocument.Parse(CrewRelease.Bounded(CacheFile, 140000), Strict);
            var d = doc.RootElement;
            Shape(d, "schema", "checkedUtc", "envelope");
            int schema = d.GetProperty("schema").GetInt32();
            Require(schema is 1 or 2, "缓存协议不符");
            long at = d.GetProperty("checkedUtc").GetInt64(), now = GithubRequests.Now;
            if (at <= 0 || at > now || (!allowExpired && now - at >= 1800)) return null;
            var release = Signed(Decode(Field(d, "envelope"), EnvelopeLimit), schema);
            return new(release, true, at);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
    static void Store(byte[] body, long at, int schema)
    {
        try { Atomic(CacheFile, new { schema, checkedUtc = at, envelope = body }); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }
    static void ClearSaved()
    {
        try { File.Delete(CacheFile); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }
    static async Task<byte[]?> Raw(HttpClient client, int schema, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var address = schema == 2 ? LatestV2Address : LatestAddress;
        using var req = new HttpRequestMessage(HttpMethod.Get, address);
        req.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
        req.Headers.CacheControl = new() { NoCache = true };
        try
        {
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            Require(res.RequestMessage?.RequestUri?.AbsoluteUri == address, "补丁索引来源异常。");
            if (res.StatusCode == HttpStatusCode.NotFound) return null;
            if (schema == 1 && ((int)res.StatusCode is 408 or 429 or >= 500)) return null;
            Require(res.StatusCode == HttpStatusCode.OK, "补丁目录访问失败（" + (int)res.StatusCode + "），请稍后重试。");
            var headers = res.Content.Headers;
            Require(headers.ContentLength is null or (> 0 and <= EnvelopeLimit) && headers.ContentEncoding.Count == 0 && !headers.Contains("Content-Range"), "静态补丁目录大小或格式异常。");
            await using var stream = await res.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            byte[] bytes = new byte[EnvelopeLimit + 1];
            int n = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token).ConfigureAwait(false);
            Require(n is > 0 and <= EnvelopeLimit && (headers.ContentLength ?? n) == n, "静态补丁目录不完整。");
            return bytes[..n];
        }
        catch (OperationCanceledException) when (schema == 1 && !ct.IsCancellationRequested) { return null; }
        catch (HttpRequestException) when (schema == 1) { return null; }
        catch (IOException) when (schema == 1) { return null; }
    }
    static async Task<byte[]?> ApiFallback(HttpClient client, CancellationToken ct)
    {
        var latest = await DiscoverAsync(ct, client).ConfigureAwait(false);
        if (latest == null) return null;
        byte[] raw, sig;
        if (latest.Version == Fixes.Version)
        {
            // The release metadata already matched the fixed 0.1.1 hashes.
            using var lease = Builtin(ct);
            raw = File.ReadAllBytes(Inside(lease.Folder, Files[0].Name));
            sig = File.ReadAllBytes(Inside(lease.Folder, Files[1].Name));
        }
        else
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(24));
            var meter = new Meter(false, false, null, latest.Total);
            raw = await Download(client, latest.Version, latest.Files[0], "", meter, limit.Token, latest.Schema).ConfigureAwait(false);
            sig = await Download(client, latest.Version, latest.Files[1], "", meter, limit.Token, latest.Schema).ConfigureAwait(false);
        }
        byte[] envelope = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, catalog = raw, signature = Encoding.ASCII.GetString(sig) });
        var release = Signed(envelope, latest.Schema);
        Require(release.Version == latest.Version && release.Files.Zip(latest.Files).All(pair => pair.First.Length == pair.Second.Length &&
            (pair.Second.Hash == null || pair.First.Hash == pair.Second.Hash)), "签名目录与 GitHub 发行记录不一致。");
        return envelope;
    }
    internal static Task<Latest?> LatestAsync(bool force, CancellationToken ct, HttpClient? transport = null)
    {
        Require(CatalogSource.Bound, "尚未绑定补丁目录公钥。");
        ct.ThrowIfCancellationRequested();
        if (!force && ReadSaved() is { } saved) return Task.FromResult<Latest?>(saved);
        return GithubRequests.Share<Latest?>("fixes-102-p2", transport, ct, async stop =>
        {
            using var own = transport == null ? new HttpClient(Handler()) { Timeout = Timeout.InfiniteTimeSpan } : null;
            var client = transport ?? own!;
            try
            {
                var schema = 2;
                var bytes = await Raw(client, schema, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if (bytes == null)
                {
                    schema = 1;
                    bytes = await Raw(client, schema, stop).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    if (bytes == null)
                    {
                        schema = 0; // ApiFallback already verifies the tag and protocol.
                        bytes = await ApiFallback(client, stop).ConfigureAwait(false);
                    }
                }
                stop.ThrowIfCancellationRequested();
                if (bytes == null) { ClearSaved(); return null; }
                var result = Signed(bytes, schema);
                // A cached signed identity can reject a rollback, never authorize a stale install.
                if (ReadSaved(true)?.Release is { } prior)
                {
                    int order = Compare(result.Version, prior.Version);
                    if (order < 0 || result.Schema < prior.Schema || order == 0 && result.Files[0].Hash != prior.Files[0].Hash)
                        throw new IOException("检查到较旧或冲突的补丁目录，已停止。");
                }
                long at = GithubRequests.Now;
                stop.ThrowIfCancellationRequested();
                Store(bytes, at, result.Schema);
                return new(result, false, at);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException("检查补丁超时，请稍后重试。"); }
            catch (HttpRequestException) { throw new IOException("无法连接 GitHub，请检查网络。"); }
            catch (InvalidDataException) { ClearSaved(); throw; }
            catch (LauncherRequired) { ClearSaved(); throw; }
        });
    }
}
