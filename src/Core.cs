global using System.IO;
global using System.IO.Compression;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Text.RegularExpressions;
global using System.Diagnostics;
global using System.Security.Cryptography;
global using static Wop.Util;
namespace Wop;

static class Util
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, MaxDepth = 32 };
    public static readonly StringComparer CI = StringComparer.OrdinalIgnoreCase;
    public static string Hash(string path) { using var f = File.OpenRead(path); return Convert.ToHexStringLower(SHA256.HashData(f)); }
    public static string? Digest(string path) => File.Exists(path) ? Hash(path) : null;
    public static string Resource(string name)
    {
        using var r = new StreamReader(typeof(Util).Assembly.GetManifestResourceStream(name)!); return r.ReadToEnd();
    }
    public static T Parse<T>(string s) => JsonSerializer.Deserialize<T>(s, Json) ?? throw new InvalidDataException("清单为空");
    public static string TextFile(string path, long limit = 4194304)
    {
        if (new FileInfo(path).Length > limit) throw new InvalidDataException("文件过大 " + Path.GetFileName(path));
        return File.ReadAllText(path);
    }
    public static string ReadEntry(ZipArchiveEntry? e)
    {
        if (e == null || e.Length > 4194304) throw new InvalidDataException("压缩包缺少有效的顶层清单");
        using var r = new StreamReader(e.Open()); return r.ReadToEnd();
    }
    public static void Atomic(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(f, value, value.GetType(), Json); f.Flush(true);
            }
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public static void Require(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
    public static bool IsVersion(string? v) => v != null && Regex.IsMatch(v, @"\A(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)\z") && Version.TryParse(v, out _);
    public static bool Sha(string? s) => s != null && Regex.IsMatch(s, @"\A[0-9a-f]{64}\z");
    public static void Plain(string path)
    {
        try { Require((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0, "不支持链接路径 " + path); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
    public static void Relative(string path)
    {
        Require(path.Length is > 0 and <= 230 && !path.Contains('\\'), "需要相对路径");
        foreach (var part in path.Split('/'))
            Require(part.Length > 0 && part == part.Trim() && !part.EndsWith('.') && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && !part.Contains('~') && !Regex.IsMatch(part, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)", RegexOptions.IgnoreCase), "无效路径 " + path);
    }
    public static string Inside(string root, string relative)
    {
        Relative(relative); Plain(root);
        foreach (var part in relative.Split('/')) { root = Path.Combine(root, part); Plain(root); }
        return root;
    }
    public static void ZipCheck(ZipArchive z, long max)
    {
        long size = 0; var names = new HashSet<string>(CI);
        Require(z.Entries.Count is > 0 and <= 10000, "压缩包文件数量不合适");
        foreach (var e in z.Entries)
        {
            string n = e.FullName.TrimEnd('/');
            Relative(n);
            Require(names.Add(n) && ((e.ExternalAttributes >> 16) & 0xf000) != 0xa000, "包内含重复路径或链接");
            size = checked(size + e.Length); Require(size <= max, "解压后文件过大");
        }
    }
}

record Fingerprints(Dictionary<string, string[]> Markers, Dictionary<string, string> Plus, Dictionary<string, string> Local);
record Installation(string Root, string BaseVersion, string Engine, string Patch, string Status, bool Ready, bool Running, bool Recovery, bool Rollback);
sealed partial class Game(string path, Fingerprints? testing = null, Func<bool>? testProcess = null)
{
    public string Root { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public string At(string name) => Inside(Root, name);
    public const string Meta = ".wop-launcher/";
    readonly Fingerprints Stamps = testing ?? Parse<Fingerprints>(Resource("fingerprints.json"));
    public static bool Valid(string root) => !string.IsNullOrWhiteSpace(root) && new[] { "WarThunderOffline.exe", "Start-Offline.ps1", "backend/mod_loader.py", "data/client-build.json", "client/win64/aces.exe" }.All(f => File.Exists(Path.Combine(root, f)));
    public bool Running()
    {
        if (testing != null && testProcess != null) return testProcess();
        foreach (var key in new[] { "WarThunderOffline", "aces", "LocalAccountBridge", "python", "pythonw" })
            foreach (var p in Process.GetProcessesByName(key))
            {
                using (p) try
                    {
                        if (p.MainModule?.FileName?.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true) return true;
                    }
                    catch (InvalidOperationException) { /* Already exited. */ }
                    catch (System.ComponentModel.Win32Exception)
                    {
                        // An elevated game may not expose its module path to the launcher.
                        if (key is "WarThunderOffline" or "aces" or "LocalAccountBridge") return true;
                    }
            }
        return false;
    }
    public void Idle(bool recovery = false)
    {
        Require(Valid(Root), "请重新选择游戏目录");
        Require(!Running(), "请先正常退出游戏和离线服务");
        Require(recovery || !Pending, "上次安装中断，请先恢复文件");
    }
    public bool Pending => File.Exists(At(Meta + "pending.json"));
    public Installation Inspect()
    {
        if (!Valid(Root)) return new(Root, "未知", "—", "—", "请选择游戏目录", false, false, false, false);
        string engine = JsonNode.Parse(TextFile(At("data/client-build.json")))?["clientVersion"]?.GetValue<string>() ?? "未知";
        var cache = new Dictionary<string, string?>(CI);
        string? Get(string f) => cache.TryGetValue(f, out var d) ? d : cache[f] = Digest(At(f));
        bool Match(Dictionary<string, string> hashes) => hashes.All(k => Get(k.Key) == k.Value);
        // Follow the managed patch chain back to the original baseline. For each
        // file, the most recent receipt must match the bytes currently on disk.
        var baseline = new Dictionary<string, string?>(CI);
        var seen = new HashSet<string>(CI);
        string? recordedVersion = null;
        bool drift = false;
        for (string? id = Current(); id != null;)
        {
            Require(seen.Add(id) && seen.Count < 1024, "补丁记录异常");
            var tx = History(id);
            recordedVersion ??= tx.Package.Version;
            foreach (var f in tx.Package.Files)
            {
                var expected = baseline.TryGetValue(f.Path, out var restored) ? restored : Get(f.Path);
                if (expected != f.After) drift = true;
                baseline[f.Path] = f.Before;
            }
            id = tx.Previous;
        }
        string? Original(string f) => baseline.TryGetValue(f, out var first) ? first : Get(f);
        // Index zero is the pre-upgrade value. Further entries are verified 0.9.5+ variants.
        int plus = Stamps.Markers.Count(x => x.Value.Skip(1).Any(known => known == Original(x.Key)));
        int old = Stamps.Markers.Count(x => Original(x.Key) == x.Value[0]);
        string version = engine != "2.61.0.11" || drift ? "未知" : plus == Stamps.Markers.Count ? "0.9.5+" : old == Stamps.Markers.Count ? "0.9.5" : "未知";
        string label = drift ? "安装后有改动" : recordedVersion != null ? "v" + recordedVersion :
            version == "0.9.5+" ? (Match(Stamps.Local) ? "本机增强版" : Match(Stamps.Plus) ? "未安装" : "本地修改版") : "未登记";
        string status = Pending ? "需要恢复" : version == "未知" ? "文件不匹配" : version == "0.9.5" ? "备份指纹匹配" : "已识别";
        return new(Root, version, engine, label, status, true, Running(), Pending, recordedVersion != null && !Pending);
    }
    internal ProcessStartInfo LaunchInfo()
    {
        Idle();
        // Let Windows honor the existing entry point's requireAdministrator manifest.
        return new ProcessStartInfo(At("WarThunderOffline.exe")) { WorkingDirectory = Root, UseShellExecute = true };
    }
    public void Start()
    {
        using var started = Process.Start(LaunchInfo());
        Require(started != null, "未能启动离线版");
    }
}
