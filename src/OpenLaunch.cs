// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed record OpenLaunchView(string Session, string Phase, string Label, int Seconds, string Hint, bool Active);

// The parent can spend minutes checking or composing before it starts a client.
// Time is for display only. Neither elapsed time nor a log line proves liveness.
sealed class OpenLaunch
{
    enum Step { Prepare, Check, Mods, Cache, Compose, Client }
    readonly string session = Guid.NewGuid().ToString("N");
    readonly string log, request, work, cache;
    readonly DateTime began = DateTime.UtcNow;
    readonly HashSet<string> existing = new(CI);
    readonly MemoryStream partial = new();
    readonly byte[] buffer = new byte[8192];
    long position;
    bool skipLine, resync, sawClient, reportedClient;
    string diagnostic = "";
    Step step;
    public OpenLaunch(string root)
    {
        log = Inside(root, "logs/launcher-263.log");
        work = Inside(root, "work");
        request = Inside(root, "work/offline263-active.request");
        cache = Inside(root, "work/mod-cache");
        try { position = new FileInfo(log).Length; }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException) { resync = true; }
        foreach (var p in Markers(cache, ".compose-").Concat(Markers(work, "login-session-"))) existing.Add(p);
    }

    static string[] Markers(string directory, string prefix)
    {
        try
        {
            if (!Directory.Exists(directory)) return [];
            Plain(directory);
            return Directory.EnumerateDirectories(directory, prefix + "*", SearchOption.TopDirectoryOnly)
                .Take(128).Where(p => Regex.IsMatch(Path.GetFileName(p)[prefix.Length..],
                    prefix == ".compose-" ? @"\A[0-9a-f]{8}\z" : @"\A[0-9a-f]{32}\z")).ToArray();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return []; }
    }
    void Advance(Step next) { if (step < next) step = next; }
    void Line(string line)
    {
        line = line.Trim('\uFEFF', '\r', ' ', '\t');
        bool checking = Regex.IsMatch(line, @"(?:^|\s)-CheckOnly(?:\s|$)", RegexOptions.IgnoreCase);
        // A truncated log may contain an old transcript. Only accept a new session header.
        if (resync)
        {
            var space = line.IndexOf(' ');
            if (!checking || space < 0 || !DateTimeOffset.TryParse(line[..space], out var time) ||
                time.UtcDateTime < began.AddSeconds(-1) || time.UtcDateTime > DateTime.UtcNow.AddSeconds(2)) return;
            resync = false;
        }
        if (line.Contains("Unverified mode GUI source "))
        {
            var detail = OpenWt.Diagnostic(line);
            if (detail != line) diagnostic = detail;
        }
        if (checking) Advance(Step.Check);
        else if (line.Contains("离线存档入口预检通过")) Advance(Step.Mods);
        else if (line.Contains("模组预检通过") || line.Contains("离线实验版会在") || Regex.IsMatch(line, @"(?:^|\s)--?Direct(?:\s|$)", RegexOptions.IgnoreCase)) Advance(Step.Cache);
        else if (line.Contains("已复用合成缓存") || line.Contains("已完成会话合成") ||
                 line.Contains("请在游戏里的本地账号窗口操作")) Advance(Step.Client);
        else if (line.Contains("实验客户端已启动，进程号") || line.Contains("检测到客户端自动重启，进程号"))
        {
            reportedClient = true;
            Advance(Step.Client);
        }
    }
    void ReadAdded()
    {
        try
        {
            Plain(log);
            using var f = File.Open(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = f.Length;
            if (length < position)
            {
                resync = true; position = 0; partial.SetLength(0); skipLine = false;
            }
            if (length - position > 65536)
            {
                position = length - 65536; partial.SetLength(0); skipLine = true;
            }
            f.Position = position;
            while (position < length)
            {
                int count = f.Read(buffer, 0, (int)Math.Min(length - position, buffer.Length));
                if (count == 0) break;
                position += count;
                foreach (byte b in buffer.AsSpan(0, count))
                {
                    if (b == '\n')
                    {
                        if (!skipLine) Line(Encoding.UTF8.GetString(partial.GetBuffer(), 0, (int)partial.Length));
                        partial.SetLength(0); skipLine = false;
                    }
                    else if (partial.Length >= 8192) skipLine = true;
                    else if (!skipLine) partial.WriteByte(b);
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
    }

    public OpenLaunchView Sample(int seconds, bool clientActive)
    {
        bool active = clientActive; sawClient |= active;
        if (!sawClient)
        {
            ReadAdded();
            if (step < Step.Client && (File.Exists(request) || Markers(work, "login-session-").Any(p => !existing.Contains(p)))) Advance(Step.Client);
            else if (step < Step.Compose && Markers(cache, ".compose-").Any(p => !existing.Contains(p))) Advance(Step.Compose);
        }
        if (active) return new(session, "running", "游戏运行中", 0, "", true);
        if (sawClient) return new(session, "closing", "客户端已退出", 0, "等待重启或结束会话", false);
        var (name, label) = step switch
        {
            Step.Check => ("check", "检查环境与模组"),
            Step.Mods => ("mods", "检查模组"),
            Step.Cache => ("cache", "检查合成缓存"),
            Step.Compose => ("compose", "合成模组缓存"),
            Step.Client => ("client", "启动客户端"),
            _ => ("prepare", "准备启动")
        };
        return new(session, name, label, seconds, step == Step.Client ? "等待客户端响应" : "更新后首次启动可能较慢", false);
    }
    public OpenLaunchView Initial(bool patch, int seconds) => new(session, "prepare", patch ? "核对版本补丁" : "准备启动", seconds, "更新后首次启动可能较慢", false);
    public OpenLaunchView Finishing() => new(session, "finishing", "正在结束会话", 0, "刷新本地状态", false);
    public OpenLaunchView Failure() => new(session, "failed", sawClient || reportedClient ? "游戏异常退出" : "启动未完成", 0, "刷新本地状态", false);
    public string? ExitProblem(int code)
    {
        if (!sawClient) ReadAdded();
        if (code != 0 && diagnostic != "") return diagnostic + "（退出码 " + code + "）";
        if (code != 0) return (sawClient || reportedClient ? "游戏异常退出" : "OpenWT 启动失败") + "（退出码 " + code + "）。\n请查看 logs/launcher-263.log。";
        if (!sawClient && !reportedClient) return "OpenWT 已退出，未检测到客户端启动。\n请检查 logs/launcher-263.log。";
        return null;
    }
    internal static bool IsSelectedClient(string root, string? path) =>
        path != null && CI.Equals(Path.GetFullPath(path), Path.Combine(root, "client", "win64", "aces.exe"));

    internal static bool ClientActive(string root)
    {
#if !STATION_ISOLATED && !CATALOG_TEST && !GROUND_LAB
        try
        {
            bool found = false;
            foreach (var p in Process.GetProcessesByName("aces"))
            {
                using (p)
                {
                    try { if (!found && IsSelectedClient(root, p.MainModule?.FileName) && !p.HasExited) found = true; }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                }
            }
            return found;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
#endif
        return false;
    }
}
