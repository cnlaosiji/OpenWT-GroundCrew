using System.Net.Http;
using System.Net;
namespace Wop;

record Release(string Repo, string Tag, string Asset, string Version, string Digest, long Bytes, string Notes);
static class Feed
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies=false,UseProxy=false }) { Timeout = TimeSpan.FromSeconds(25) };
    static Feed() { Http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenWT-GroundCrew/"+CrewUpdate.Current); }
    public static string Repository(string value)
    {
        string s = value.Trim().TrimEnd('/');
        Require(Regex.IsMatch(s, @"\Ahttps://github\.com/[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9_.-]{1,100}\z")
            && !s.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && !s.EndsWith("/.") && !s.EndsWith("/.."), "请填写公开 GitHub 仓库首页地址");
        return s;
    }
    static async Task<HttpResponseMessage> Open(string url, CancellationToken ct, HttpClient? transport)
    {
        var u = new Uri(url);
        for (int i = 0; i < 6; i++)
        {
            Require(u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && u.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com", "下载地址不受支持");
            var r = await (transport ?? Http).GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
            if (r.IsSuccessStatusCode) return r;
            using (r)
            {
                if ((int)r.StatusCode is 301 or 302 or 303 or 307 or 308 && r.Headers.Location != null) { u = new(u, r.Headers.Location); continue; }
                throw new IOException((int)r.StatusCode switch { 403 => "GitHub 拒绝访问附件（403）", 429 => "下载请求过于频繁，请稍后重试", 404 => "未找到公开仓库或正式 Release", _ => "GitHub 返回 " + (int)r.StatusCode });
            }
        }
        throw new IOException("重定向次数过多");
    }
    public static Release Decode(string repo, string filename, JsonElement root)
    {
        Require(!root.GetProperty("draft").GetBoolean() && !root.GetProperty("prerelease").GetBoolean(), "仅支持正式发行版");
        string tag = root.GetProperty("tag_name").GetString() ?? "";
        Require(tag.StartsWith('v') && IsVersion(tag[1..]), "标签需要使用 v1.2.3 格式");
        var files = root.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == filename).ToArray();
        Require(files.Length == 1, "Release 缺少附件 " + filename);
        var item = files[0];
        string digest = item.TryGetProperty("digest", out var d) ? d.GetString() ?? "" : "";
        Require(digest.StartsWith("sha256:") && Sha(digest[7..]), "附件缺少 SHA-256，请使用本地导入并手动核对");
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new(Repository(repo), tag, filename, tag[1..], digest[7..], item.GetProperty("size").GetInt64(), notes[..Math.Min(4000, notes.Length)]);
    }
    public static async Task<Release> Latest(string repo, string asset, CancellationToken token, HttpClient? transport = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token); limit.CancelAfter(TimeSpan.FromSeconds(18));
        return await GithubRequests.Metadata(Repository(repo),Http,transport,limit.Token,metadata=>{
            using var json=JsonDocument.Parse(metadata,new JsonDocumentOptions{AllowDuplicateProperties=false,MaxDepth=32});
            var result=Decode(repo,asset,json.RootElement);
            Require(result.Bytes is >0 and <2147483648,"附件大小无效");
            return result;
        });
    }
    public static async Task Download(Release r, string file, Action<int> report, CancellationToken token, HttpClient? transport = null)
    {
        Require(r.Bytes is > 0 and < 2147483648, "附件大小无效");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token); limit.CancelAfter(TimeSpan.FromMinutes(30));
        using var res = await Open(r.Repo + "/releases/download/" + r.Tag + "/" + r.Asset, limit.Token, transport);
        using var input = await res.Content.ReadAsStreamAsync(limit.Token);
        using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
        {
            byte[] buffer = new byte[131072]; int read, last = -1;
            while ((read = await input.ReadAsync(buffer, limit.Token)) > 0)
            {
                Require(output.Position + read <= r.Bytes, "附件长度异常"); await output.WriteAsync(buffer.AsMemory(0, read), limit.Token);
                int p = (int)(output.Position * 100 / r.Bytes); if (p != last) { report(p); last = p; }
            }
            Require(output.Length == r.Bytes, "下载未完成");
        }
        Require(Hash(file) == r.Digest, "下载校验失败，未安装");
    }
}
