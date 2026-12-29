// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

static class FirstTest
{
    public const string ReadOnly = "请通过快捷设置调整低清提示";
    const string ArchiveWarning = "高清资源包请在游戏设置中预检";
    static readonly HashSet<string> PackFolders = new(CI)
    {
        "content.hq", "hq_tex", "pkg_cockpits", "pkg_infantry_hq", "uhq_vehicles", "uhq_aircraft", "uhq_environment"
    };
    internal static bool HqName(string leaf)=>ResourcePath(leaf)||Regex.IsMatch(leaf, @"^0?[1-4][ _.\-、]*(?:标准|陆战|空战|地图|环境|超)*高清", RegexOptions.IgnoreCase);
    internal static bool ResourcePath(string name) => name.Split('/', '\\').Any(part => PackFolders.Contains(part.TrimEnd(' ', '.')));
    public static bool Protected(string id) => CI.Equals(id, Station.NoticeId);
    public static void CheckSource(string path)
    {
        string leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        const string patchWarning="请将综合补丁拖入窗口或打开游戏版本补丁页";
        Require(!CI.Equals(leaf,Station.CumulativeId+".zip")&&!CI.Equals(leaf,"fixes-catalog.json"),patchWarning);
        Require(!HqName(leaf), ArchiveWarning);
        if (Directory.Exists(path))
        {
            foreach (string prefix in new[] { "", "client", "client/patch", "patch" })
            {
                var folder = prefix == "" ? path : Inside(path, prefix);
                if (Directory.Exists(folder)) Require(!Directory.EnumerateDirectories(folder).Any(d => ResourcePath(Path.GetFileName(d))), ArchiveWarning);
            }
            return;
        }
        // Check the directory of a ZIP even if renamed to another supported format.
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[4];
        if (file.Read(header) != 4 || !header.SequenceEqual("PK\u0003\u0004"u8))
        {
            if (!CI.Equals(Path.GetExtension(path), ".zip")) return;
        }
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        Require(!zip.Entries.Any(e=>CI.Equals(e.Name,"OpenWTLauncher.exe")||CI.Equals(e.Name,"patch-manifest.json")||CI.Equals(e.Name,"fixes-catalog.json")||CI.Equals(e.Name,Station.CumulativeId+".zip")),"这不是普通模组，请将安装包直接拖入窗口。");
        Require(!(zip.GetEntry("fixes.json")!=null && zip.GetEntry("delta.json")!=null),patchWarning);
        foreach (var entry in zip.Entries) Require(!ResourcePath(entry.FullName), ArchiveWarning);
    }
    public static void CheckNative(string[] args)
    {
        if (args[0] == "sniff") foreach (var source in args.Skip(1)) CheckSource(source);
        if (args[0] is "preview" or "apply" or "force-uninstall" or "resolve" or "order")
        {
            foreach (var target in args.Skip(1))
            {
                var parts = target.Split('|');
                Require(!parts.Any(Protected), ReadOnly);
                if (args.Length > 1 && args[1] == "install" && parts.Length == 3) CheckSource(parts[0]);
            }
        }
    }
}
