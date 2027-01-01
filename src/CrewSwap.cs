using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Wop;

// The running executable is the only authority for an update. No command line
// accepts a target, parent PID, key, arbitrary command or replacement path.
static class CrewSwap
{
    const string Prefix = ".groundcrew-";
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint id);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint id);

    internal static string Name()
    {
        string name = Path.GetFileName(CrewUpdate.Executable);
        Require(name is "OpenWTLauncher.exe" or "WOPLauncher.exe", "请保留原启动器文件名 OpenWTLauncher.exe 或 WOPLauncher.exe");
        return name;
    }
    internal static void CheckPath(string root)
    {
        Require(Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Fixed, "自更新需要本地固定磁盘");
        for (var d = new DirectoryInfo(root); d != null; d = d.Parent) Plain(d.FullName);
    }
    static Process Start(string file, string? option)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = option != null, WorkingDirectory = Path.GetDirectoryName(file)! };
        if (option != null) info.ArgumentList.Add(option);
        return Process.Start(info) ?? throw new IOException("无法启动更新进程");
    }
    static string DigestStream(Stream content)
    {
        content.Position = 0; return Convert.ToHexStringLower(SHA256.HashData(content));
    }
    internal static void Copy(Stream content, string path)
    {
        content.Position = 0;
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        content.CopyTo(file); file.Flush(true);
    }
    static void Inspect(string path, CrewRelease item)
    {
        Plain(path);
        using var file = File.OpenRead(path);
        CrewUpdate.VerifyInstall(item, file);
        item.VerifyProduct(path);
    }

    // Called only after the launcher user explicitly selects exit and update.
    public static async Task Arm(Envelope envelope, FileStream asset)
    {
        var item = envelope.Read();
        CrewUpdate.VerifyInstall(item, asset);
        string name = Name(), root = Path.GetDirectoryName(CrewUpdate.Executable)!;
        CheckPath(root); Plain(CrewUpdate.Executable);
        if (!CrewUpdate.IsBeta && item.Channel == "beta")
            await CrewRecovery.Preserve(root);
        string id = Prefix + Guid.NewGuid().ToString("N");
        string folder = Inside(root, id);
        Require(!Directory.Exists(folder), "更新临时目录已存在");
        Directory.CreateDirectory(folder); CheckPath(folder);
        string helper = Inside(folder, name), next = Inside(folder, "verified.new");
        using var source = File.OpenRead(CrewUpdate.Executable);
        Copy(asset, next); Inspect(next, item);
        Copy(source, helper);
        using var hold = File.OpenRead(helper);
        Require(DigestStream(hold) == DigestStream(source), "启动器备份校验失败");
        using var server = new NamedPipeServerStream(id, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var child = Start(helper, "--gc-swap");
        await server.WaitForConnectionAsync(timeout.Token);
        Require(GetNamedPipeClientProcessId(server.SafePipeHandle, out uint peer) && peer == child.Id, "辅助进程身份不匹配");
        byte[] packet = JsonSerializer.SerializeToUtf8Bytes(envelope);
        await server.WriteAsync(BitConverter.GetBytes(packet.Length), timeout.Token);
        await server.WriteAsync(packet, timeout.Token);
        byte[] ready = new byte[1]; await server.ReadExactlyAsync(ready, timeout.Token);
        Require(ready[0] == 1 && !child.HasExited, "退出替换准备失败");
        await server.WriteAsync(new byte[] { 2 }, timeout.Token);
    }

    public static int Run()
    {
        if (!CrewUpdate.Bound) return 3;
        try
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(CrewUpdate.Executable)!);
            Require(Regex.IsMatch(dir.Name, @"\A\.groundcrew-[0-9a-f]{32}\z"), "无效的备份目录");
            CheckPath(dir.FullName);
            var root = dir.Parent!.FullName;
            var target = Inside(root, Name());
            var next = Inside(dir.FullName, "verified.new");
            Plain(CrewUpdate.Executable);
            using var own = File.OpenRead(CrewUpdate.Executable);
            string original = DigestStream(own);
            using var pipe = new NamedPipeClientStream(".", dir.Name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(5000);
            Require(GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint id), "更新请求缺少启动器");
            using var parent = Process.GetProcessById((int)id);
            Require(CI.Equals(parent.MainModule?.FileName, target) && original == Hash(target), "请求来自其他程序");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            byte[] size = new byte[4];
            pipe.ReadExactlyAsync(size, limit.Token).AsTask().GetAwaiter().GetResult();
            int length = BitConverter.ToInt32(size); Require(length is > 0 and < 100000, "请求过大");
            byte[] packet = new byte[length];
            pipe.ReadExactlyAsync(packet, limit.Token).AsTask().GetAwaiter().GetResult();
            var envelope = JsonSerializer.Deserialize<Envelope>(packet)!;
            var item = envelope.Read();
            if (!CrewUpdate.IsBeta && item.Channel == "beta") CrewRecovery.RequireOriginal(root, target);
            Inspect(next, item);
            pipe.WriteByte(1);
            byte[] confirm = new byte[1];
            pipe.ReadExactlyAsync(confirm, limit.Token).AsTask().GetAwaiter().GetResult();
            Require(confirm[0] == 2, "请求未确认");
            string status = CrewUpdate.Status;
#if GROUND_LAB
            status=Path.Combine(root,"test-profile","groundcrew-result.json");
#endif
            string outcome = "failed", message = "更新未完成";
            Mutex? gate = null;
            bool first = false;
            try
            {
                Require(parent.WaitForExit(60000), "原启动器仍在运行，已取消更新");
                gate = new Mutex(true, CrewUpdate.Gate, out first);
                Require(first, "启动器已重新打开，本次更新已取消");
                CheckPath(dir.FullName); Plain(target);
                Require(Hash(target) == original, "原启动器在下载后被更改");
                Inspect(next, item);
                if (!CrewUpdate.IsBeta && item.Channel == "beta") CrewRecovery.RequireOriginal(root, target);
                Atomic(status, new { outcome = "pending", message = "上次替换未完成确认。请核对当前版本，测试版可从更新页恢复稳定版。", backup = dir.Name, original, target = item.Version });
                File.Replace(next, target, null);
                try
                {
                    using var pin = File.OpenRead(target);
                    CrewUpdate.VerifyInstall(item, pin);
                    using var health = Start(target, "--gc-health");
                    if (!health.WaitForExit(55000))
                    {
                        // Only this private probe, never a game process or an existing launcher.
                        if (!health.HasExited) { health.Kill(); health.WaitForExit(5000); }
                        throw new IOException("新版本启动超时");
                    }
                    Require(health.ExitCode == 0, "新版本界面检查失败");
                    outcome = "installed"; message = "已更新至 v" + item.Version + "，启动检查通过。";
                }
                catch (Exception failure)
                {
                    string restore = Inside(dir.FullName, "restore.new");
                    Copy(own, restore);
                    Require(Hash(restore) == original && Hash(target) == item.Sha256, "文件已被外部更改，已保留备份");
                    File.Replace(restore, target, null);
                    Require(Hash(target) == original, "恢复校验失败");
                    outcome = "restored"; message = failure.Message + "，已自动恢复 v" + CrewUpdate.Current + "。";
                }
            }
            catch (Exception e) { message = "地勤站更新失败：" + e.Message + "。备份在 " + dir.Name; }
            // Persist the final outcome before handing the ordinary instance slot back.
            void SaveResult() => Atomic(status, new { outcome, message, backup = dir.Name, original, target = item.Version });
            try { SaveResult(); }
            finally
            {
                if (first) gate!.ReleaseMutex();
                gate?.Dispose();
            }
            if (outcome != "installed") return 4;
#if GROUND_LAB
            // Existing lab cycles can validate real signed EXEs. Never open their normal UI.
            string allow = Path.Combine(root, "mock", "isolated.restart");
            if (!File.Exists(allow) || File.ReadAllText(allow).Trim() != item.Sha256) return 0;
#endif
            // Relaunch is a one-shot convenience, outside the replacement / rollback block.
            // No forwarded arguments, no shell, no stored path and no automatic retry.
            try
            {
                CheckPath(root);
                Plain(target);
                if (Mutex.TryOpenExisting(CrewUpdate.Gate, out var active))
                {
                    active.Dispose();
                    return 0;
                }
                // The update lock is gone. Recheck the final bytes under a short read
                // handle so a different executable cannot take their place at launch.
                using var final = File.OpenRead(target);
                CrewUpdate.VerifyInstall(item, final);
                item.VerifyProduct(target);
                using var launched = Start(target, null);
            }
            catch (Exception)
            {
                message = "已更新至 v" + item.Version + "，未能自动重启。请从原位置打开地勤站。";
                SaveResult();
            }
            return 0;
        }
        catch { return 3; }
    }
}
