// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;

namespace Wop;

internal static partial class FixesTransport
{
    const string Project = "cnlaosiji/OpenWT-GroundCrew-Updates";
    const string ReleaseList = "https://api.github.com/repos/" + Project + "/releases?per_page=100&page=";
    const string TagPrefix = Station.CumulativeId + "-v";
    const string V2Tag = Station.CumulativeId + "-p2-v";
    const string AssetsRoot = "https://github.com/" + Project + "/releases/download/";
    const int ListLimit = 4 << 20;
    internal sealed record Release(string Version, Asset[] Files, byte[]? Catalog = null, byte[]? Signature = null, int Schema = 1)
    {
        public string[] Targets { get; init; } = [];
        public string[] Includes { get; init; } = [];
        public string Minimum { get; init; } = "";
        public string Notes { get; init; } = "";
        public string[][] Details { get; init; } = [];
        public string ModeHash { get; init; } = "";
        public int Total => Catalog == null ? Files.Sum(f => f.Length) : Files[2].Length;
    }
    internal static bool ValidVersion(string value) => value.Length <= 17 &&
        Regex.IsMatch(value, @"\A(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\.(?:0|[1-9][0-9]{0,4})\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) &&
        System.Version.TryParse(value, out var v) && v >= new System.Version(Fixes.Version);
    internal static int Compare(string a, string b)
    {
        Require(ValidVersion(a) && ValidVersion(b), "补丁版本无效");
        return System.Version.Parse(a).CompareTo(System.Version.Parse(b));
    }
    internal static string AssetUrl(string version, string name, int schema = 1)
    {
        Require(ValidVersion(version) && Files.Any(x => x.Name == name), "补丁附件地址无效");
        Require(schema == 1 || schema == 2 && Compare(version, "0.1.3") >= 0, "补丁协议与版本不一致");
        return AssetsRoot + (schema == 2 ? V2Tag : TagPrefix) + version + "/" + name;
    }

    static Release ParseRelease(JsonObject item, string version, int schema)
    {
        Require(item["assets"] is JsonArray { Count: > 0 and <= 128 }, "发行附件列表异常");
        var assets = new List<Asset>();
        foreach (var expected in Files)
        {
            var matches = item.Rows("assets").Where(a => string.Equals(a.Str("name"), expected.Name, StringComparison.OrdinalIgnoreCase)).ToArray();
            Require(matches.Length == 1, "补丁附件缺失或重复");
            var a = matches[0];
            Require(a.Str("name") == expected.Name && a.Str("state") == "uploaded" &&
                a.Str("browser_download_url") == AssetUrl(version, expected.Name, schema), "补丁附件来源异常");
            var length = a["size"]!.GetValue<int>();
            Limit(expected.Name, length);
            string? hash = null;
            if (a["digest"] != null)
            {
                var digest = a.Str("digest");
                Require(digest.StartsWith("sha256:", StringComparison.Ordinal) && Sha(digest[7..]), "附件摘要格式异常");
                hash = digest[7..];
            }
            if (version == Fixes.Version)
            {
                Require(length == expected.Length && (hash == null || hash == expected.Hash), "同版补丁附件与内置版本不一致");
                hash = expected.Hash;
            }
            assets.Add(new(expected.Name, expected.Label, length, hash));
        }
        return new(version, assets.ToArray(), Schema: schema);
    }
    internal static void Limit(string name, long size)
    {
        long cap = name switch
        {
            "fixes-catalog.json" => 65536,
            "fixes-catalog.json.sig" => 88,
            Station.CumulativeId + ".zip" => 1 << 20,
            _ => 0
        };
        Require(size > 0 && size <= cap && (cap != 88 || size == 88), "补丁附件长度异常");
    }
    internal static async Task<Release?> DiscoverAsync(CancellationToken ct, HttpClient? transport = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var own = transport == null ? new HttpClient(Handler()) { Timeout = Timeout.InfiniteTimeSpan } : null;
        var client = transport ?? own!;
        string? best = null;
        int selectedSchema = 0;
        JsonObject? latest = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            for (int page = 1; page <= 5; page++)
            {
                var url = ReleaseList + page.ToString(System.Globalization.CultureInfo.InvariantCulture);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                request.Headers.CacheControl = new() { NoCache = true };
                using var res = await GithubRequests.Send(client, request, timeout.Token).ConfigureAwait(false);
                if (res.StatusCode != HttpStatusCode.OK || res.RequestMessage?.RequestUri?.AbsoluteUri != url)
                    throw new IOException("无法读取 GitHub 发行列表。");
                Require(res.Content.Headers.ContentEncoding.Count == 0 && res.Content.Headers.ContentLength is null or (> 0 and <= ListLimit), "发行列表过大或格式异常");
                await using var input = await res.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                byte[] data = new byte[ListLimit + 1];
                var n = await input.ReadAtLeastAsync(data, data.Length, false, timeout.Token).ConfigureAwait(false);
                Require(n <= ListLimit && (res.Content.Headers.ContentLength ?? n) == n, "发行列表大小异常");
                var list = JsonNode.Parse(data.AsSpan(0, n), null, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 24 })!.AsArray();
                Require(list.Count <= 100, "发行列表条目过多");
                foreach (var row in list)
                {
                    if (row is not JsonObject entry || entry["draft"]?.GetValue<bool>() != false ||
                        entry["prerelease"]?.GetValue<bool>() != false) continue;
                    var tag = entry.Str("tag_name");
                    int schema = tag.StartsWith(V2Tag, StringComparison.Ordinal) ? 2 : 1;
                    string prefix = schema == 2 ? V2Tag : TagPrefix;
                    if (!tag.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var version = tag[prefix.Length..];
                    if (!ValidVersion(version)) continue;
                    Require(seen.Add(version), "发行标签重复，请重新检查");
                    if (best == null || Compare(version, best) > 0) { best = version; latest = entry; selectedSchema = schema; }
                }
                if (list.Count < 100) return latest == null ? null : ParseRelease(latest, best!, selectedSchema);
            }
            throw new IOException("发行列表过长，无法确定最新补丁。");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("检查补丁超时，请稍后重试。"); }
        catch (HttpRequestException) { throw new IOException("无法连接 GitHub，请检查网络。"); }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or FormatException or OverflowException or NullReferenceException)
        {
            throw new InvalidDataException("发行列表格式异常。");
        }
    }
    internal static bool IsBaseline(Stream zip) => zip.Length == Files[2].Length && Convert.ToHexStringLower(SHA256.HashData(zip)) == Files[2].Hash;
    internal static void MatchBuiltin(string folder)
    {
        foreach (var f in Files) Require(Hash(Inside(folder, f.Name)) == f.Hash, "内置基线摘要不一致");
    }
    internal static Lease Builtin(CancellationToken ct)
    {
        var parts = new byte[Files.Length][];
        for (int i = 0; i < Files.Length; i++)
        {
            var file = Files[i];
            using var stream = typeof(FixesTransport).Assembly.GetManifestResourceStream("builtin." + file.Name) ?? throw new IOException("缺少内置补丁");
            Require(stream.Length == file.Length, "内置附件长度异常");
            stream.ReadExactly(parts[i] = new byte[file.Length]);
            Require(Convert.ToHexStringLower(SHA256.HashData(parts[i])) == file.Hash, "内置附件校验失败");
        }
        return new Lease(parts, false, false, ct);
    }
}
