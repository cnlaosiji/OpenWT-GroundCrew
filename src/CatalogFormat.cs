using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Wop;

record ModFile(string File, string Url, long Size, string Sha256);
record Offer(string Id, string Version, string BuildId, string Name, string Kind, string Category, string Author,
    string Description, string Notes, string[]? Dependencies, ModFile Mod, ModFile? Adapter)
{
    public bool VersionPatch => string.Equals(Category,"版本补丁",StringComparison.Ordinal);
    public IEnumerable<ModFile> Assets() { yield return Mod; if (Adapter != null) yield return Adapter; }
}
record SignedIndex(int Schema, Offer[] Mods)
{
    public const string Repo = "https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates";
    public const string Url = Repo + "/releases/latest/download/catalog.json";
    public const string Fire = "wop.fc";
    static void Check(bool ok, string why) { if (!ok) throw new InvalidDataException(why); }
    static void Fields(JsonElement obj, string required, string optional = "")
    {
        Check(obj.ValueKind == JsonValueKind.Object, "目录字段类型错误");
        var fields = required.Split(' ').ToHashSet();
        var other = optional.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        foreach (var prop in obj.EnumerateObject()) Check(fields.Remove(prop.Name) || other.Remove(prop.Name), "目录存在未知或重复字段 " + prop.Name);
        Check(fields.Count == 0, "目录缺少字段 " + string.Join(", ", fields));
    }
    static string Text(JsonElement item, string key, int limit = 256, bool optional = false)
    {
        if (optional && !item.TryGetProperty(key, out _)) return "";
        var s = item.GetProperty(key).GetString();
        Check(s != null && s.Length <= limit && (optional || !string.IsNullOrWhiteSpace(s)) && !s.Contains('\0'), "目录字段无效 " + key);
        return s!;
    }
    public static bool ValidId(string s) => s.Length <= 100 && Regex.IsMatch(s, @"\A(?!core(?:\.|$))[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*\z") &&
        !Regex.IsMatch(s, @"\A(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)");
    public static bool ValidVer(string s) => Regex.IsMatch(s, @"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z") && Version.TryParse(s, out _);
    static string[] Ids(JsonElement a)
    {
        Check(a.ValueKind == JsonValueKind.Array, "依赖需要字符串 ID 数组");
        var ids = a.EnumerateArray().Select(v => v.GetString() ?? "").ToArray();
        Check(ids.All(ValidId) && ids.Distinct().Count() == ids.Length, "依赖 ID 重复或无效");
        return ids;
    }
    public static SignedIndex Verify(string key, byte[] raw, byte[] sig, Action? signatureVerified = null)
    {
        CrewRelease.VerifySignature(key, raw, sig);
        signatureVerified?.Invoke();
        using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement; Fields(root, "schema product mods");
        int schema = root.GetProperty("schema").GetInt32();
        Check(schema is 1 or 2 && Text(root, "product") == "OpenWT-GroundCrew-Updates", "目录版本或产品不匹配");
        var list = new List<Offer>(); var ids = new HashSet<string>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in root.GetProperty("mods").EnumerateArray())
        {
            const string common = "id version buildId apiVersion mod notes";
            if (schema == 1) Fields(m, common + " adapter");
            else Fields(m, common + " name kind", "author category description dependencies adapter");
            string id = Text(m, "id"), v = Text(m, "version"), build = Text(m, "buildId"), kind = schema == 1 ? "paired" : Text(m, "kind");
            Check(id != "wop.fc.adapter" && ValidId(id) && ids.Add(id) && ValidVer(v) && m.GetProperty("apiVersion").GetInt32() == 2, "模组 ID、版本或 API 不受支持 " + id);
            Check(kind is "native" or "paired" && (kind == "paired") == m.TryGetProperty("adapter", out _) &&
                (id == Fire) == (kind == "paired"), "缺少受信任的适配器，或配套包类型错误 " + id);
            ModFile Asset(string field, string file)
            {
                var a = m.GetProperty(field); Fields(a, "file url size sha256");
                string link = Repo + "/releases/download/" + id + "-v" + v + "/" + file;
                long size = a.GetProperty("size").GetInt64(); string hash = Text(a, "sha256");
                Check(Text(a, "file") == file && names.Add(file) && Text(a, "url", 512) == link, "附件来源或文件名错误 " + file);
                Check(size is > 0 and <= 134217728 && Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z"), "附件大小或摘要错误 " + file);
                return new(file, link, size, hash);
            }
            string[]? deps = m.TryGetProperty("dependencies", out var dep) ? Ids(dep) : null;
            Check(deps == null || !deps.Contains(id), "不能依赖自身 " + id);
            list.Add(new(id, v, build, schema == 1 ? "AI仿玩家向火控调优" : Text(m, "name"), kind, Text(m, "category", 128, true),
                Text(m, "author", 256, true), Text(m, "description", 4096, true), Text(m, "notes", 16000, true), deps,
                Asset("mod", id + ".zip"), kind == "paired" ? Asset("adapter", id + ".adapter.zip") : null));
        }
        Check(list.Count is > 0 and <= 128, "目录条目数量无效");
        return new(schema, list.ToArray());
    }
    public static void VerifyFile(string path, ModFile asset)
    {
        using var f = File.OpenRead(path);
        Check(f.Length == asset.Size && Convert.ToHexStringLower(SHA256.HashData(f)) == asset.Sha256, "文件长度或 SHA-256 不符 " + asset.File);
    }
    public static string[] Inspect(string path, Offer item)
    {
        using var zip = ZipFile.OpenRead(path);
        Check(zip.Entries.Count is > 0 and <= 10000, "模组文件数量异常");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long size = 0;
        foreach (var e in zip.Entries)
        {
            var n = e.FullName.TrimEnd('/');
            Check(!n.Contains('\\') && n.Split('/').All(x => x.Length > 0 && x == x.Trim() && !x.EndsWith('.') && x.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
               && names.Add(n) && ((e.ExternalAttributes >> 16) & 0xf000) != 0xa000 && (size = checked(size + e.Length)) <= 536870912, "不安全的模组目录或压缩数据");
            Check(!n.EndsWith("/mod.json", StringComparison.OrdinalIgnoreCase), "统一目录每个 ZIP 只能含一个根模组");
        }
        var entry = zip.GetEntry("mod.json") ?? throw new InvalidDataException("缺少根 mod.json");
        Check(entry.Length <= 4194304, "模组清单过大");
        using var stream = entry.Open(); using var doc = JsonDocument.Parse(stream); var obj = doc.RootElement;
        var keys = new HashSet<string>();
        Check(obj.EnumerateObject().All(p => keys.Add(p.Name)) && Text(obj, "id") == item.Id && Text(obj, "version") == item.Version &&
            obj.GetProperty("apiVersion").GetInt32() == 2, "模组声明与签名目录不符 " + item.Id);
        var deps = obj.TryGetProperty("dependencies", out var d) ? Ids(d) : Array.Empty<string>();
        Check(item.Dependencies == null || deps.ToHashSet().SetEquals(item.Dependencies), "模组实际依赖与目录不符 " + item.Id);
        return deps;
    }
}
