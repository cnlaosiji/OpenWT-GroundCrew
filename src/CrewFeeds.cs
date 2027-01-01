// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Wop;

internal sealed record CrewNotice(long Id, string Title, string Body);

internal static class CrewFeeds
{
    const string Base = "https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew/main/downloads/";
    const string ResourcesUrl = Base + "openwt-resources.json";
    const string NoticeUrl = Base + "announcement.json";
    // Original signed envelope. Recheck with the compiled launcher key on every fallback.
    const string Fallback = "ew0KICAicGF5bG9hZCI6ICJleUp6WTJobGJXRWlPakVzSW5CeWIyUjFZM1FpT2lKUGNHVnVWMVF0UjNKdmRXNWtRM0psZHlJc0ltdHBibVFpT2lKdmNHVnVkM1F0Y21WemIzVnlZMlZ6SWl3aWNISnZkbWxrWlhJaU9pSnhkV0Z5YXlJc0luVnliQ0k2SW1oMGRIQnpPaTh2Y0dGdUxuRjFZWEpyTG1OdUwzTXZNVFkyTkRkaU9HWmxZemN6UDNCM1pEMUVWemhPSW4wPSIsDQogICJzaWduYXR1cmUiOiAiMnhLT2RqZmkzM2pleFJ6aWV0SUdqaUVKUTk4Y2VQd2U3ZEUvMmJQYWNvaTJENVJKbUlsU1VvZTI4T1cyaDY1TjBwR3FXQXRjVnRDVHJ5MnJwSGZQRUE9PSINCn0K";
    const int ResourceLimit = 8192, NoticeLimit = 32768;
    static readonly HttpClient Client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseProxy = false, UseCookies = false, Credentials = null,
        AutomaticDecompression = DecompressionMethods.None, ActivityHeadersPropagator = null,
        MaxResponseHeadersLength = 32, ConnectTimeout = TimeSpan.FromSeconds(4)
    });

    static void Require(bool condition)
    {
        if (!condition) throw new InvalidDataException("地勤站信息校验失败。");
    }

    static JsonElement Strict(byte[] raw, int limit, params string[] names)
    {
        Require(raw.Length > 0 && raw.Length <= limit && !raw.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 2 });
        var root = doc.RootElement;
        Require(root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == names.Length &&
                names.All(name => root.TryGetProperty(name, out _)));
        return root.Clone();
    }

    static byte[] Decode(string text)
    {
        byte[] data = Convert.FromBase64String(text);
        Require(data.Length > 0 && Convert.ToBase64String(data) == text);
        return data;
    }

    static byte[] Signed(byte[] envelope, int limit)
    {
        Require(CrewUpdate.Bound);
        var root = Strict(envelope, limit, "payload", "signature");
        byte[] raw = Decode(root.GetProperty("payload").GetString() ?? "");
        string sig = root.GetProperty("signature").GetString() ?? "";
        Require(sig.Length == 88 && Decode(sig).Length == 64);
        CrewRelease.VerifySignature(CrewUpdate.Key, raw, Encoding.ASCII.GetBytes(sig));
        return raw;
    }

    static void Identity(JsonElement p, string kind) =>
        Require(p.GetProperty("schema").GetRawText() == "1" &&
                p.GetProperty("product").GetString() == "OpenWT-GroundCrew" &&
                p.GetProperty("kind").GetString() == kind);

    internal static string ResourcePayload(byte[] bytes)
    {
        var p = Strict(bytes, ResourceLimit, "schema","product","kind","provider","url");
        Identity(p, "openwt-resources");
        Require(p.GetProperty("provider").GetString() == "quark");
        var url = p.GetProperty("url").GetString() ?? "";
        Require(Regex.IsMatch(url, @"\Ahttps://pan\.quark\.cn/s/[A-Za-z0-9]+\?pwd=[A-Za-z0-9]{4}\z",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking));
        return url;
    }

    internal static CrewNotice NoticePayload(byte[] bytes)
    {
        var p = Strict(bytes, NoticeLimit, "schema","product","kind","id","title","body");
        Identity(p, "announcement");
        long id = p.GetProperty("id").GetInt64();
        Require(id is >= 1 and <= 9007199254740991L);
        static string Plain(JsonElement node, int max, bool lines)
        {
            var value = node.GetString() ?? "";
            Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max);
            foreach (var c in value)
            {
                if (lines && c == '\n') continue;
                Require(!char.IsControl(c) && c is not ('<' or '>' or '\u2028' or '\u2029') &&
                    char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format);
            }
            return value;
        }
        return new(id, Plain(p.GetProperty("title"), 80, false), Plain(p.GetProperty("body"), 2000, true));
    }

    internal static CrewNotice ParseNotice(byte[] envelope) => NoticePayload(Signed(envelope, NoticeLimit));
    internal static string ParseResources(byte[] envelope) => ResourcePayload(Signed(envelope, ResourceLimit));

    static async Task<byte[]> Read(HttpClient client, string endpoint, int max, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
        request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        var headers = response.Content.Headers;
        Require(response.RequestMessage?.RequestUri?.AbsoluteUri == endpoint && response.StatusCode == HttpStatusCode.OK &&
            headers.ContentEncoding.Count == 0 && headers.ContentRange == null &&
            (headers.ContentLength is null || headers.ContentLength > 0 && headers.ContentLength <= max));
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        byte[] buf = new byte[max + 1];
        int n = await stream.ReadAtLeastAsync(buf, buf.Length, false, timeout.Token).ConfigureAwait(false);
        Require(n > 0 && n <= max && (headers.ContentLength ?? n) == n);
        ct.ThrowIfCancellationRequested();
        return buf[..n];
    }

    // These feeds are optional. Do not surface remote strings, parser errors or query parameters.
    static async Task<T?> TryLoad<T>(HttpClient transport, string url, int cap, Func<byte[],T> parse,
        CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        if (!CrewUpdate.Bound) return null;
        try { return parse(await Read(transport, url, cap, ct).ConfigureAwait(false)); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ct.ThrowIfCancellationRequested();
            return null;
        }
    }

    internal static Task<CrewNotice?> Latest(CancellationToken ct) => Latest(ct, Client);
    internal static Task<CrewNotice?> Latest(CancellationToken ct, HttpClient transport) =>
        TryLoad(transport, NoticeUrl, NoticeLimit, ParseNotice, ct);
    internal static Task<string> Resources(CancellationToken ct) => Resources(ct, Client);
    internal static async Task<string> Resources(CancellationToken ct, HttpClient transport)
    {
        string? url = await TryLoad(transport, ResourcesUrl, ResourceLimit, ParseResources, ct).ConfigureAwait(false);
        if (url != null) return url;
        ct.ThrowIfCancellationRequested();
        try { return ParseResources(Convert.FromBase64String(Fallback)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ""; }
    }
}
