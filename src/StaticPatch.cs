// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;
namespace Wop;

internal static partial class FixesTransport
{
    internal const string LatestAddress = "https://raw.githubusercontent.com/" + Project + "/main/fixes/1.0.2/latest.json";
    const int EnvelopeLimit = 96 * 1024;
    internal sealed record Latest(Release Release, bool Cached, long CheckedUtc);
    static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false, MaxDepth = 12 };
    static string CacheFile => Inside(CrewUpdate.Home, "fixes-latest-102.json");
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

    // This parser enforces the tool's v1 contract before any ZIP is requested.
    // The pinned local client verifies everything again, including the payload.
    internal static Release Signed(byte[] body)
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
            Shape(d, "schema", "product", "id", "version", "openwtVersion", "buildId", "category", "cumulative", "includes", "notes", "package", "members");
            string version = Field(d, "version"), notes = Field(d, "notes");
            Require(d.GetProperty("schema").GetInt32() == 1 && Field(d, "product") == "OpenWT-GroundCrew-Fixes" &&
                Field(d, "id") == Station.CumulativeId && Field(d, "openwtVersion") == "1.0.2" && Field(d, "buildId") == Standalone.Target &&
                Field(d, "category") == "版本补丁" && d.GetProperty("cumulative").GetBoolean() && ValidVersion(version), "补丁版本、类型或目标构建不匹配。");
            var includes = d.GetProperty("includes").EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
            Require(includes.Length is >= 2 and <= 256 && includes.Distinct().Count() == includes.Length &&
                includes.Contains("GC102-001") && includes.Contains("GC102-002") && includes.All(i => Regex.IsMatch(i, @"\AGC102-[0-9]{3,5}\z")) &&
                !string.IsNullOrWhiteSpace(notes) && notes.Length <= 4096 && !notes.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')), "累积修复列表或说明无效。");
            var members = d.GetProperty("members");
            Shape(members, "delta.json", "fixes.json", "FIXES.md");
            Require(members.EnumerateObject().All(p => Sha(p.Value.GetString())), "补丁成员摘要无效。");
            var package = d.GetProperty("package");
            Shape(package, "file", "url", "size", "sha256");
            string name = Field(package, "file"), hash = Field(package, "sha256");
            int length = package.GetProperty("size").GetInt32();
            Require(name == Files[2].Name && Field(package, "url") == AssetUrl(version, name) && Sha(hash), "补丁地址或摘要不匹配。");
            Limit(name, length);
            Asset[] assets = [
                Files[0] with {Length=raw.Length,Hash=Convert.ToHexStringLower(SHA256.HashData(raw))},
                Files[1] with {Length=sig.Length,Hash=Convert.ToHexStringLower(SHA256.HashData(sig))},
                Files[2] with {Length=length,Hash=hash}];
            if (version == Fixes.Version) Require(assets.SequenceEqual(Files), "补丁与内置基线不一致。");
            return new(version, assets, raw, sig);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException or KeyNotFoundException)
        {
            throw new InvalidDataException("补丁目录格式无效，已停止。");
        }
    }
    static Latest? ReadSaved()
    {
        try
        {
            using var doc = JsonDocument.Parse(CrewRelease.Bounded(CacheFile, 140000), Strict);
            var d = doc.RootElement;
            Shape(d, "checkedUtc", "envelope");
            long at = d.GetProperty("checkedUtc").GetInt64();
            long now = GithubRequests.Now;
            if (at <= 0 || at > now || now - at >= 1800) { Store(null, 0); return null; }
            var release = Signed(Decode(Field(d, "envelope"), EnvelopeLimit));
            return new(release, true, at);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Store(null, 0); return null; }
    }
    static void Store(byte[]? body, long at)
    {
        try
        {
            if (body == null) { File.Delete(CacheFile); return; }
            Atomic(CacheFile, new { checkedUtc = at, envelope = body });
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }
    static async Task<byte[]?> Raw(HttpClient client, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestAddress);
        req.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
        req.Headers.CacheControl = new() { NoCache = true };
        try
        {
            using var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            Require(res.RequestMessage?.RequestUri?.AbsoluteUri == LatestAddress, "补丁索引来源异常。");
            if ((int)res.StatusCode is 404 or 408 or 429 or >= 500) return null;
            Require(res.StatusCode == HttpStatusCode.OK, "静态补丁目录访问失败（" + (int)res.StatusCode + "）。");
            var headers = res.Content.Headers;
            Require(headers.ContentLength is null or (> 0 and <= EnvelopeLimit) && headers.ContentEncoding.Count == 0, "静态补丁目录大小或格式异常。");
            await using var stream = await res.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            byte[] bytes = new byte[EnvelopeLimit + 1];
            int n = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token).ConfigureAwait(false);
            Require(n is > 0 and <= EnvelopeLimit && (headers.ContentLength ?? n) == n, "静态补丁目录不完整。");
            return bytes[..n];
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (IOException) { return null; }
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
            raw = await Download(client, latest.Version, latest.Files[0], "", meter, limit.Token).ConfigureAwait(false);
            sig = await Download(client, latest.Version, latest.Files[1], "", meter, limit.Token).ConfigureAwait(false);
        }
        byte[] envelope = JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, catalog = raw, signature = Encoding.ASCII.GetString(sig) });
        var release = Signed(envelope);
        Require(release.Version == latest.Version && release.Files.Zip(latest.Files).All(pair => pair.First.Length == pair.Second.Length &&
            (pair.Second.Hash == null || pair.First.Hash == pair.Second.Hash)), "签名目录与 GitHub 发行记录不一致。");
        return envelope;
    }
    internal static Task<Latest?> LatestAsync(bool force, CancellationToken ct, HttpClient? transport = null)
    {
        Require(CatalogSource.Bound, "尚未绑定补丁目录公钥。");
        ct.ThrowIfCancellationRequested();
        if (!force && ReadSaved() is { } saved) return Task.FromResult<Latest?>(saved);
        return GithubRequests.Share<Latest?>("fixes-102", transport, ct, async stop =>
        {
            using var own = transport == null ? new HttpClient(Handler()) { Timeout = Timeout.InfiniteTimeSpan } : null;
            var client = transport ?? own!;
            try
            {
                var bytes = await Raw(client, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                bytes ??= await ApiFallback(client, stop).ConfigureAwait(false);
                stop.ThrowIfCancellationRequested();
                if (bytes == null) { Store(null, 0); return null; }
                var result = Signed(bytes);
                long at = GithubRequests.Now;
                stop.ThrowIfCancellationRequested();
                Store(bytes, at);
                return new(result, false, at);
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested) { throw new IOException("检查补丁超时，请稍后重试。"); }
            catch (HttpRequestException) { throw new IOException("无法连接 GitHub，请检查网络。"); }
            catch (InvalidDataException) { Store(null, 0); throw; }
        });
    }
}
