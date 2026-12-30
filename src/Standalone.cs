using System.Windows;
namespace Wop;

static class Standalone
{
    public const string Store = ".wop-launcher/standalone/";
    public const string Target = "2.63.0.32-9501ac2dfa2269b3";
    public static bool Pending(OpenWt ctx) => File.Exists(ctx.At(Store + "pending.json"));
    public static bool CanRestore(OpenWt ctx) => File.Exists(ctx.At(Store + "last.json"));

    // Run only the reviewed helper embedded in this EXE. The download is a data
    // stream, never a program directory, module search path or shell command.
    public static async Task<JsonObject> Run(OpenWt ctx, string action, string zip, string token, Action<string, int> report)
    {
        Require(action is "preview" or "install" or "undo" or "recover", "未知独立包操作");
        ctx.Available(action == "recover");
        ExistingPair.RequireMutable(ctx);
        Require(!Process.GetProcessesByName("OpenWT贴花管理器").Any(), "请先退出贴花管理器");
        var verified=action=="preview"?await Fixes.VerifiedOverlay(ctx,true):new Dictionary<string,string>();
        if(action=="undo"&&File.Exists(ctx.At("work/"+Station.CumulativeId+"/installed.json")))throw new IOException("请先回退游戏版本补丁，再撤销本体升级。");
        var start = new ProcessStartInfo(ctx.At("runtime/python/python.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = ctx.Root,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "-I", "-B", "-S", "-X", "utf8", "-", action, zip, token }) start.ArgumentList.Add(arg);
        using var worker = Process.Start(start) ?? throw new IOException("无法启动内置数据更新工具");
        var errors = worker.StandardError.ReadToEndAsync();
        var source = Resource("standalone.py").Replace("@BASE_TABLE@", Resource("standalone-base.json")).Replace("@SIGNED_TARGETS@",JsonSerializer.Serialize(verified));
        await worker.StandardInput.WriteAsync(source);
        worker.StandardInput.Close();
        JsonObject? result = null;
        while (await worker.StandardOutput.ReadLineAsync() is string line)
        {
            var msg = JsonNode.Parse(line)!.AsObject();
            if (msg["ok"] != null) result = msg;
            else report(msg.Str("label"), msg["percent"]!.GetValue<int>());
        }
        await worker.WaitForExitAsync();
        var stderr = await errors;
        if (result == null) throw new InvalidDataException("独立包检查未返回结果。" + stderr[..Math.Min(stderr.Length, 400)]);
        if (!result.Flag("ok") || worker.ExitCode != 0) throw new IOException(result.Str("error"));
        return result["result"]!.AsObject();
    }
    public static string Lines(JsonObject plan, string name) => string.Join("\n", plan[name]!.AsArray().Select(x => x?.ToString()));
    public static string Notes(JsonObject p, string file)
    {
        var text = new StringBuilder();
        text.AppendLine(Path.GetFileName(file));
        text.AppendLine($"本地 {p.Str("installedVersion")}　→　OpenWT {p.Str("version")}");
        if (p["warnings"]!.AsArray().Any(w => w?.ToString().Contains("wop.fc") == true))
            text.AppendLine("注意　此次升级会替换合成器，旧版 wop.fc 可能失效。");
        text.AppendLine("当前构建　" + p.Str("source"));
        text.AppendLine("声明来源　" + p.Str("declared"));
        text.AppendLine("目标构建　" + p.Str("target"));
        text.AppendLine($"替换或新增 {p["changed"]!.AsArray().Count} 个文件，补齐 {p.Str("decals")} 份贴花纹理。");
        text.AppendLine($"需预留 {p["required"]!.GetValue<long>() / 1048576d:F0} MiB，剩余 {p["free"]!.GetValue<long>() / 1073741824d:F1} GiB。");
        foreach (var key in new[] { "blocked", "conflicts", "warnings" })
        {
            var detail = Lines(p, key); if (detail.Length == 0) continue;
            text.AppendLine("\n" + (key == "blocked" ? "禁止安装" : key == "conflicts" ? "将备份并替换的本地改动" : "兼容性提示"));
            text.AppendLine(detail);
        }
        text.AppendLine("\n已核对指定 ZIP 的 SHA-256，未验证发行者数字签名。");
        text.AppendLine(p.Str("hash"));
        return text.ToString();
    }
}

sealed partial class Shell
{
    async Task<string?> StandaloneUpdate(OpenWt ctx, string file)
    {
        void Report(string s, int n) => Progress(s, n);
        Progress("正在核对独立升级包");
        var plan = await Standalone.Run(ctx, "preview", file, "-", Report);
        string notes = Standalone.Notes(plan, file);
        bool stop = plan.Flag("already") || plan["blocked"]!.AsArray().Count != 0;
        if (plan.Flag("already")) notes = "当前已安装目标版本，无需重复更新。\n\n" + notes;
        while (true)
        {
            var answer = await Ask("独立升级包 · 安装预览", notes,
                stop ? ["查看更新日志"] : ["查看更新日志", "查看文件清单", "继续确认"]);
            if (answer < 0) return null;
            if (answer == 0) { await Ask("更新日志 · 本地文本", plan.Str("log"), []); continue; }
            if (!stop && answer == 1) { await Ask("本次文件变更", Standalone.Lines(plan, "changed"), []); continue; }
            Require(!stop && answer == 2, "当前无法安装");
            break;
        }
        if (await Ask("最后确认 · 将替换游戏文件",
            "安装到 " + ctx.Root + "\n" + plan.Str("source") + " → " + plan.Str("target") +
            "\n\n" + Standalone.Lines(plan, "conflicts") + "\n" + Standalone.Lines(plan, "warnings") +
            "\n\n将备份到游戏目录下的 .wop-launcher/standalone。存档和 Mod 保持原样。程序文件会被替换，仅在信任此来源时继续。", ["确认备份并安装"]) != 0) return null;
        Progress("重新核对文件并准备备份");
        var result = await Standalone.Run(ctx, "install", file, plan.Str("token"), Report);
        return await FinishStandalone(result);
    }
    async Task<string?> StandaloneRestore(OpenWt ctx, bool pending)
    {
        if (await Ask(pending ? "恢复中断的独立升级" : "撤销独立升级",
            "将恢复升级前的受管文件（包括语言包和合成器），只撤销本次新增的贴花缓存，保留玩家存档和模组。若文件在升级后被修改，将停止并提示。", ["确认恢复"]) != 0) return null;
        Progress("核验备份与当前文件");
        var result = await Standalone.Run(ctx, pending ? "recover" : "undo", "-", "-", (s, p) => Progress(s, p));
        return await FinishStandalone(result);
    }
    async Task<string?> FinishStandalone(JsonObject result)
    {
        // Do not automatically execute newly installed scripts.
        open?.Fixes.Dispose();open = null; state = null; mods.Clear(); updates.Clear(); hints.Clear();
        await Ask("独立升级 · 操作完成", result.Str("message") + "\n\n备份目录　" + result.Str("backup") +
          (result["warnings"] == null ? "" : "\n\n" + Standalone.Lines(result, "warnings")) +
          "\n\n请重新打开启动器后使用新版本。", []);
        writing = false; Close(); return null;
    }
}
