using System.Runtime.InteropServices;

namespace Wop;

// The OpenWT v3 launcher stages differences in LocalAppData. Only OpenWT.exe
// publishes config.blk, committing one-shot settings after successful startup.
sealed class OpenOptions
{
    readonly string file;
    readonly string video;
    readonly string videoStamp;
    string? stamp;
    readonly Dictionary<string, string> defaults = new();
    Dictionary<string, string> pending = new();
    public string Driver { get; }
    public bool Dlss { get; }
    public bool EditDlss { get; }
    public bool Changed => pending.Keys.Any(k => k != "min");
    public Dictionary<string, string> Values => defaults.ToDictionary(p => p.Key, p => pending.GetValueOrDefault(p.Key, p.Value));
    public Dictionary<string, string[]> Choices { get; } = new()
    {
        ["mode"] = ["fullscreenwindowed", "windowed", "fullscreen"],
        ["fps"] = ["0", "60", "90", "120", "144", "165"],
        ["menu"] = ["0", "30", "60", "90", "120"],
        ["aa"] = ["balanced", "quality", "performance"],
        ["lang"] = ["Chinese", "English"],
        ["tex"] = ["low", "medium", "high"],
        ["shadow"] = ["low", "medium", "high"],
        ["water"] = ["low", "medium", "high"]
    };
    static readonly Dictionary<string, string> Fields = new()
    {
        ["mode"] = "video.mode",
        ["res"] = "video.resolution",
        ["sync"] = "video.vsync",
        ["fps"] = "video.fpsLimit",
        ["menu"] = "video.menuFpsLimit",
        ["aa"] = "video.antialiasing_upscaling",
        ["tex"] = "graphics.texquality",
        ["shadow"] = "graphics.shadowQuality",
        ["water"] = "graphics.waterQuality",
        ["lang"] = "language",
        ["sound"] = "sound.fmod_sound_enable",
        ["hi"] = "debug.screenshotHiRes",
        ["jpg"] = "debug.screenshotAsJpeg"
    };
    static Dictionary<string, string> ReadVideo(string text)
    {
        var result = new Dictionary<string, string>(); var stack = new Stack<string>();
        var parts = Regex.Matches(text, @"(?m)//[^\n]*|(?<section>\w+)\s*\{|(?<end>\})|(?<key>\w+)\s*:\w+\s*=\s*(?:""(?<v>[^""]*)""|(?<v>[^\s;}]+))");
        foreach (Match m in parts)
        {
            if (m.Groups["section"].Success) stack.Push(m.Groups["section"].Value);
            else if (m.Groups["end"].Success) { if (stack.Count > 0) stack.Pop(); }
            else if (m.Groups["key"].Success && stack.Count <= 1)
            {
                string k = (stack.Count == 0 ? "" : stack.Peek() + ".") + m.Groups["key"].Value;
                result[k] = m.Groups["v"].Value;
            }
        }
        return result;
    }
    public OpenOptions(Game game, string? isolatedPrefs = null)
    {
        video = game.At("client/config.blk"); videoStamp = Hash(video);
#if STATION_ISOLATED
        isolatedPrefs=Path.Combine(CrewUpdate.Home,isolatedPrefs==null?"video.json":"smoke-"+Guid.NewGuid().ToString("N")+".json");
#endif
        file = isolatedPrefs ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WT263Launcher", "settings.json");
        Plain(Path.GetDirectoryName(file)!); Plain(file);
        var cfg = ReadVideo(TextFile(video));
        foreach (var f in Fields) defaults[f.Key] = cfg.GetValueOrDefault(f.Value, "");
        defaults["login"] = "no"; defaults["debug"] = "no"; defaults["min"] = "yes";
        Driver = cfg.GetValueOrDefault("video.driver", "—").ToUpperInvariant();
        Dlss = cfg.GetValueOrDefault("video.antialiasing_mode") == "dlss";
        EditDlss = Dlss && PrimaryRtx(); Choices["res"] = Resolutions();
        stamp = Digest(file);
        if (stamp != null) pending = Parse<Dictionary<string, string>>(TextFile(file));
    }
    public void Save(string key, string value)
    {
        var edits = new Dictionary<string, string>();
        if (key == "preset")
        {
            string[] values = value switch
            {
                "fast" => ["low", "low", "low"],
                "normal" => ["high", "medium", "high"],
                "fine" => ["high", "high", "high"],
                _ => throw new InvalidDataException("未知画质预设")
            };
            edits["tex"] = values[0]; edits["shadow"] = values[1]; edits["water"] = values[2];
        }
        else edits.Add(key, value);
        var next = new Dictionary<string, string>(pending);
        foreach (var (k, v) in edits)
        {
            Require(defaults.ContainsKey(k) && (k != "aa" || EditDlss) && (Choices.TryGetValue(k, out var list) ? list.Contains(v) : v is "yes" or "no"), "当前设备或版本不支持该选项");
            if (v == defaults[k]) next.Remove(k); else next[k] = v;
        }
        Plain(file);
        Require(stamp == Digest(file) && videoStamp == Digest(video), "设置已从外部更改，请重新扫描后再修改。");
        Atomic(file, next); stamp = Hash(file); pending = next;
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW")]
    static extern bool Mode(nint device, int index, byte[] mode);
    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW")]
    static extern bool Device(nint device, int index, byte[] info, int flags);
    static string[] Resolutions()
    {
        // DEVMODEW display layout: orientation, bits per pixel, width, height and flags.
        var modes = new HashSet<(int W, int H)>();
        byte[] dm = new byte[220]; BitConverter.TryWriteBytes(dm.AsSpan(68), (short)dm.Length);
        if (Mode(0, -1, dm))
        {
            int orientation = BitConverter.ToInt32(dm, 84);
            for (int i = 0; Mode(0, i, dm); i++)
            {
                int x = BitConverter.ToInt32(dm, 172), y = BitConverter.ToInt32(dm, 176);
                if (x >= 800 && y >= 600 && BitConverter.ToInt32(dm, 168) >= 24 && (BitConverter.ToInt32(dm, 180) & 2) == 0 && BitConverter.ToInt32(dm, 84) == orientation) modes.Add((x, y));
            }
        }
        return ["auto", .. modes.OrderByDescending(v => v.W * v.H).Select(v => $"{v.W} x {v.H}")];
    }
    static bool PrimaryRtx()
    {
        byte[] d = new byte[840]; BitConverter.TryWriteBytes(d, d.Length);
        for (int i = 0; Device(0, i, d, 0); i++)
        {
            if ((BitConverter.ToInt32(d, 324) & 5) != 5) continue;
            return Encoding.Unicode.GetString(d, 328, 256).Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase)
                && Encoding.Unicode.GetString(d, 68, 256).Contains("RTX", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }
}
