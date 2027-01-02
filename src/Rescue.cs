// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Runtime.InteropServices;
namespace Wop;

static class Rescue
{
    // Only the swap child sets this flag. It can suppress the shortcut, never authorize it.
    internal const string RestartFlag = "GROUND_CREW_SWAP_CHILD";
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    internal static bool Eligible(bool beta,int argc,bool restarted) => beta && argc == 0 && !restarted;
    internal static bool Busy()
    {
        try
        {
            foreach (var key in new[] { "aces", "OpenWT", "WarThunderOffline", "LocalAccountBridge" })
            {
                var matches = Process.GetProcessesByName(key);
                foreach (var p in matches) p.Dispose();
                if (matches.Length != 0) return true;
            }
            if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners().Any(p => p.Port == 46263)) return true;
            var config = Path.Combine(CrewUpdate.Home, "settings.json");
            string saved = File.Exists(config) ? Parse<Settings>(TextFile(config)).Folder : "";
            foreach (var root in new[] { saved, AppContext.BaseDirectory })
            {
                if (!OpenWt.Detect(root) && !Game.Valid(root)) continue;
                var game = new Game(root);
                if (game.Running() || game.Pending) return true;
                foreach (var path in new[] { "work/release-263.lock", "work/offline263-active.request",
                    "work/groundcrew-hq/txn", "work/update-txn", "work/mod-runtime/pending-change",
                    Standalone.Store + "pending.json" })
                    if (Directory.Exists(game.At(path)) || File.Exists(game.At(path))) return true;
                foreach (var p in Process.GetProcessesByName("启动器"))
                    using (p) if (CI.Equals(p.MainModule?.FileName, game.At("启动器.exe"))) return true;
            }
            return false;
        }
        catch { return true; }
    }
    internal static bool TryRestore(int argc)
    {
        if (!Eligible(CrewUpdate.IsBeta, argc, Environment.GetEnvironmentVariable(RestartFlag) == "1")
            || GetAsyncKeyState(0x10) >= 0) return false;
        const string title = "地勤站 · 回退稳定版";
        try
        {
            var target = CrewUpdate.RollbackVersion;
            if (target.Length == 0)
            {
                MessageBox.Show("未找到可信稳定版备份。请下载正式版玩家包。", title);
                return false;
            }
            if (Busy()) { MessageBox.Show("请退出游戏并完成待处理任务后重试。",title); return false; }
            var answer = MessageBox.Show($"测试版 v{CrewUpdate.Current} → 稳定版 v{target}\n请先退出游戏。若已装陆战 AI 2.3.0，建议先在下载中心撤回，旧版可能无法管理它。\n仅还原启动器，不恢复游戏、模组或存档。\n确认退出并回退？完成后会自动重启地勤站。",
                title, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            if (answer != MessageBoxResult.OK) return false;
            if (Busy() || CrewUpdate.RollbackVersion != target)
            {
                MessageBox.Show("游戏状态或备份发生变化，本次未回退。", title); return false;
            }
            CrewUpdate.ArmRollback().GetAwaiter().GetResult();
            return true;
        }
        catch { MessageBox.Show("未能准备回退，请检查备份和目录权限，或使用正式版玩家包。",title); return false; }
    }
}
