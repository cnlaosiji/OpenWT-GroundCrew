// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace Wop;

// A route changes only the transport of an already verified Release asset.
// No endpoint may come from a catalog, a mod or a redirect.
internal static class DownloadRoute
{
    static volatile string origin = "";
    internal static string Normalize(string? value)
    {
        var input = value?.Trim() ?? "";
        if (input == "") return "";
        if (input.Length > 270 || !Regex.IsMatch(input,
            @"\Ahttps://(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}(?::443)?/?\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) ||
            !Uri.TryCreate(input, UriKind.Absolute, out var u) || u.HostNameType != UriHostNameType.Dns ||
            u.Host.Length > 253 || u.IsLoopback || u.Host is "github.com" or "localhost" ||
            u.Host.EndsWith(".localhost", StringComparison.Ordinal) || u.Host.EndsWith(".local", StringComparison.Ordinal))
            throw new InvalidDataException("请填写可信的 HTTPS 加速站根地址，不含路径、账号或参数。留空恢复直连。");
        return "https://" + u.IdnHost;
    }
    internal static void Configure(string? value) => origin = Normalize(value);

    // Only accept the existing two public release URL formats. Keep signed URLs unchanged.
    static bool Supported(string url)
    {
        const string launcher = CrewRelease.Repo + "/releases/download/";
        const string updates = SignedIndex.Repo + "/releases/download/";
        if (url.StartsWith(launcher, StringComparison.Ordinal))
            return Regex.IsMatch(url[launcher.Length..], @"\Av[0-9]+\.[0-9]+\.[0-9]+/OpenWTLauncher\.exe\z");
        if (!url.StartsWith(updates, StringComparison.Ordinal)) return false;
        var parts = url[updates.Length..].Split('/');
        if (parts.Length != 2) return false;
        int split = parts[0].IndexOf("-v", StringComparison.Ordinal);
        if (split <= 0) return false;
        string id = parts[0][..split];
        return SignedIndex.ValidId(id) && SignedIndex.ValidVer(parts[0][(split + 2)..]) &&
            (parts[1] == id + ".zip" || (id == SignedIndex.Fire && parts[1] == id + ".adapter.zip"));
    }

    internal static async Task<HttpResponseMessage> Asset(string url, long offset, long size, CancellationToken ct,
        Func<string, long, CancellationToken, Task<HttpResponseMessage>> open)
    {
        ct.ThrowIfCancellationRequested();
        if (!Supported(url) || offset < 0 || offset >= size)
            throw new InvalidDataException("更新附件来源或续传位置无效");
        string server = origin;
        if (server.Length != 0)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            HttpResponseMessage? response = null;
            try
            {
                response = await open(server + "/" + url, offset, deadline.Token).ConfigureAwait(false);
                var headers = response.Content.Headers;
                var range = headers.ContentRange;
                bool valid = offset == 0 ? response.StatusCode == HttpStatusCode.OK :
                    response.StatusCode == HttpStatusCode.PartialContent && range?.Unit == "bytes" &&
                    range.From == offset && range.To == size - 1 && range.Length == size;
                if (valid && headers.ContentEncoding.Count == 0 &&
                    !string.Equals(headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase) &&
                    (headers.ContentLength == null || headers.ContentLength == size - offset))
                {
                    var accepted = response;
                    response = null;
                    return accepted;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or InvalidDataException or UriFormatException)
            {
                ct.ThrowIfCancellationRequested();
            }
            finally { response?.Dispose(); }
        }
        ct.ThrowIfCancellationRequested();
        return await open(url, offset, ct).ConfigureAwait(false);
    }
}
