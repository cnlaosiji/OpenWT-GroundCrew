namespace Wop;

record ModInfo(string Id, string Name, string Version, string Author, string? Repo, bool Enabled, bool Builtin, string Source, string? Cover, string? Error, string[] Dependencies, string[]? Tags = null);
sealed partial class Game
{
    public static bool BuiltIn(string key) => key is "m1agds" or "zbd100";
    static bool ModId(string? s) => s != null && Regex.IsMatch(s, @"\A[a-z][a-z0-9_]{1,47}\z");
    JsonObject Config()
    {
        var p = At("Mod/config.json");
        var cfg = File.Exists(p) ? JsonNode.Parse(TextFile(p))!.AsObject() : new JsonObject { ["apiVersion"] = 1, ["enabled"] = new JsonObject() };
        Require((int?)cfg["apiVersion"] == 1 && cfg["enabled"] is JsonObject, "模组开关配置异常，已停止写入");
        return cfg;
    }
    internal static string? Image(Stream stream)
    {
        using var bytes = new MemoryStream(); stream.CopyTo(bytes); var data = bytes.ToArray();
        if (data.Length < 24 || !data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return null;
        for (int i = 16; i <= 20; i += 4) if (System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i, 4)) > 4096) return null;
        return "data:image/png;base64," + Convert.ToBase64String(data);
    }
    static ModInfo Describe(string path, JsonObject? settings, bool withCover = true)
    {
        Plain(path);
        string src = Path.GetFileName(path); bool folder = Directory.Exists(path);
        using var zip = folder ? null : ZipFile.OpenRead(path);
        if (zip != null) ZipCheck(zip, 128L << 20);
        string json = folder ? TextFile(Inside(path, "mod.json")) : ReadEntry(zip!.GetEntry("mod.json"));
        var doc = JsonNode.Parse(json)!.AsObject();
        string id = (string?)doc["id"] ?? "", version = (string?)doc["version"] ?? "";
        Require((int?)doc["apiVersion"] == 1 && ModId(id) && version.Length is > 0 and <= 40, "不兼容的模组 API、ID 或版本");
        bool builtin = BuiltIn(id);
        Require(!builtin || folder && CI.Equals(src, id), "不能用其他包替换游戏内置模组");
        string? cover = null;
        if (withCover)
        {
            if (folder)
            {
                var pic = Inside(path, "preview.png");
                if (File.Exists(pic) && new FileInfo(pic).Length <= 3 << 20) { using var input = File.OpenRead(pic); cover = Image(input); }
            }
            else if (zip!.GetEntry("preview.png") is { Length: <= 3145728 } e) { using var input = e.Open(); cover = Image(input); }
        }
        string name = builtin ? (id == "m1agds" ? "M1 AGDS" : "ZBD100") : (string?)doc["name"] ?? id;
        string author = (string?)doc["author"] ?? (id switch { "m1agds" => "乌与声明、表里之间", "zbd100" => "无风の涟", _ => "未署名" });
        string? repo = builtin ? null : (string?)doc["github"];
        if (!string.IsNullOrWhiteSpace(repo)) repo = Feed.Repository(repo); else repo = null;
        var deps = doc["dependencies"]?.Deserialize<string[]>() ?? [];
        Require(deps.All(ModId) && !deps.Contains(id) && deps.Distinct().Count() == deps.Length, "模组依赖声明无效");
        bool on = builtin || ((bool?)settings?[id] ?? (bool?)doc["defaultEnabled"] ?? true);
        return new(id, name, version, author, repo, on, builtin, src, cover, null, deps, ModTags.Classify(doc));
    }
    public List<ModInfo> Mods()
    {
        var result = new List<ModInfo>(); string dir = At("Mod"); if (!Directory.Exists(dir)) return result;
        var flags = Config()["enabled"]!.AsObject();
        foreach (var p in Directory.EnumerateFileSystemEntries(dir).OrderBy(x => x, CI))
        {
            try
            {
                if (Directory.Exists(p) ? !File.Exists(Path.Combine(p, "mod.json")) : !CI.Equals(Path.GetExtension(p), ".zip")) continue;
                result.Add(Describe(p, flags));
            }
            catch (Exception ex) { result.Add(new("", Path.GetFileName(p), "—", "—", null, false, false, Path.GetFileName(p), null, ex.Message, [])); }
        }
        return result.Select(x => x.Id != "" && result.Count(y => y.Id == x.Id) > 1 ? x with { Error = "同一 ID 存在多个模组" } : x).ToList();
    }
    public void Toggle(string id, bool value)
    {
        Idle(); var list = Mods();
        var mod = list.Single(x => x.Id == id && x.Error == null);
        Require(!mod.Builtin, "内置模组由游戏管理");
        if (value) Require(mod.Dependencies.All(d => list.Any(x => x.Id == d && x.Enabled && x.Error == null)), "请先启用依赖模组");
        else Require(!list.Any(x => x.Enabled && x.Dependencies.Contains(id)), "其他已启用模组依赖此项");
        var cfg = Config(); cfg["enabled"]![id] = value; Atomic(At("Mod/config.json"), cfg);
    }
    public ModInfo ReviewMod(string zip, string? expectedId = null, string? version = null)
    {
        Idle();
        FirstTest.CheckSource(zip);
        var mod = Describe(zip, null, false);
        if (expectedId != null) Require(expectedId == mod.Id && version == mod.Version, "模组 ID 或发布版本不匹配");
        var list = Mods();
        var old = list.SingleOrDefault(x => x.Id == mod.Id);
        if (old != null)
        {
            Require(!old.Builtin && old.Error == null, "内置或冲突的模组不可覆盖");
            Require(IsVersion(old.Version) && IsVersion(mod.Version) && Version.Parse(mod.Version) > Version.Parse(old.Version), "只接受更高版本的模组");
            Require(CI.Equals(old.Repo, mod.Repo), "模组更新地址发生变化，请人工核对来源");
        }
        else Require(expectedId == null, "待更新的模组已移除");
        Require(mod.Dependencies.All(d => list.Any(x => x.Id == d && x.Error == null)), "缺少依赖模组 " + string.Join(", ", mod.Dependencies));
        return mod;
    }
    public void InstallMod(string zip, string sha, string? expectedId = null, string? version = null)
    {
        using var held = File.Open(zip, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(Hash(zip) == sha, "模组包已变化");
        var mod = ReviewMod(zip, expectedId, version);
        var old = Mods().SingleOrDefault(m => m.Id == mod.Id);
        string id = Guid.NewGuid().ToString("N"), stage = At(Meta + "mods/" + id + "/incoming.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
        WriteChecked(held, stage, sha);
        string dest = At("Mod/" + mod.Id + ".zip");
        string? original = old == null ? null : At("Mod/" + old.Source);
        bool folder = original != null && Directory.Exists(original);
        if (!folder && original != null) dest = original;
        if (folder || original == null) Require(!Path.Exists(dest), "存在同名文件，未覆盖");
        Idle(); Directory.CreateDirectory(At("Mod"));
        string backup = At(Meta + "mods/" + id + "/previous");
        if (folder) Directory.Move(original!, backup);
        try
        {
            if (!folder && original != null) File.Replace(stage, dest, backup);
            else File.Move(stage, dest);
        }
        catch
        {
            if (folder) Directory.Move(backup, original!); throw;
        }
    }
}
