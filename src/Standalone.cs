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
        Require(action is "preview" or "install" or "repair" or "undo" or "recover", "未知独立包操作");
        ctx.Available(action == "recover");
        ExistingPair.RequireMutable(ctx);
        Require(!Process.GetProcessesByName("OpenWT贴花管理器").Any(), "请先退出贴花管理器");
        Require(action!="install" || !Fixes.Supported(ctx),"已是 1.0.2，请重新预览可修复的文件。");
        var verified=action is "preview" or "repair" ? await Fixes.VerifiedOverlay(ctx,true) : new Dictionary<string,string>();
        void CheckRepair()
        {
            ctx.Available();
            ExistingPair.RequireMutable(ctx);
            string receipt=ctx.At("work/"+Station.CumulativeId+"/installed.json");
            Require(Fixes.Supported(ctx) && verified.Count==0 && !File.Exists(receipt) && !Directory.Exists(receipt)
                && !Pending(ctx), "已安装补丁或存在待完成任务，不能修复本体。");
        }
        if(action=="repair")
        {
            Require(Sha(token) && Path.IsPathFullyQualified(zip) && CI.Equals(Path.GetExtension(zip),".zip"),"修复预览已失效，请重新选择原始 ZIP。");
            CheckRepair();
        }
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
        var answer=result["result"]!.AsObject();
        if(action=="preview" && answer.Flag("repair")) { CheckRepair(); RepairFile(answer); }
        return answer;
    }
    const string ZipHash="49e723ee5bd8902c2d7de08f6237ac2091f9f8dab1f2ca624ca64561e383291d";
    internal static string RepairFile(JsonObject plan)
    {
        const string invalid="修复预览不符合要求，请重新核对本体和原始 ZIP。";
        Require(plan.Flag("repair") && plan["already"]?.GetValue<bool>()==false &&
            plan["repairMissing"]?.GetValue<bool>()!=null && plan.Str("source")==Target && plan.Str("target")==Target &&
            plan.Str("installedVersion")=="1.0.2" && plan.Str("version")=="1.0.2" && plan.Str("hash")==ZipHash &&
            plan["blocked"] is JsonArray {Count:0} && plan["conflicts"] is JsonArray {Count:0} &&
            plan["changed"] is JsonArray {Count:1} && plan["decals"]?.GetValue<int>()==0 && Sha(plan.Str("token")),invalid);
        string name=plan["changed"]![0]!.GetValue<string>();
        Require(name is "client/win64/aces.exe" or "client/gui.vromfs.bin" or "backend/maps.py" or
            "backend/service.py" or "core/reactive_gui.py" or "manifests/published.json",invalid);
        return name;
    }
    internal static async Task<bool> ApproveRepair(JsonObject plan,Func<string,string,string[],Task<int>> ask)
    {
        string name=RepairFile(plan);
        bool missing=plan.Flag("repairMissing");
        string change=missing?"补齐缺失文件":"替换旧版文件";
        string backup=missing?"原件缺失，将保存缺失记录和修复来源。":"先备份旧文件，再用原始 ZIP 中的 1.0.2 文件替换。";
        string summary=change+"\n"+name+"\n\n"+backup+"\n备份目录　"+Store+"repairs/\n保留已有的升级备份，存档和模组不变。";
        if (plan["warnings"] is JsonArray {Count:>1}) summary+="\n\n"+Lines(plan,"warnings");
        if (await ask("修复 1.0.2 本体文件",summary,["继续确认"])!=0) return false;
        return await ask("确认修复 1.0.2 本体文件",change+"\n"+name+"\n\n仅修复这一项，保留已有的升级备份。",["确认修复"])==0;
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
        if (plan.Flag("repair"))
        {
            string name=Standalone.RepairFile(plan);
            if (!await Standalone.ApproveRepair(plan,Ask)) return null;
            Progress("复核原始 ZIP 和本体，准备修复");
            var repaired=await Standalone.Run(ctx,"repair",file,plan.Str("token"),Report);
            Require(repaired.Flag("repair") && repaired["changed"] is JsonArray {Count:1} &&
                repaired["changed"]![0]?.GetValue<string>()==name &&
                Regex.IsMatch(repaired.Str("backup"),@"\A\.wop-launcher/standalone/repairs/[a-f0-9]{32}\z"),
                "未能核对修复结果，请重新打开地勤站检查本地状态。");
            return await FinishStandalone(repaired);
        }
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
        bool repair=result.Flag("repair");
        await Ask(repair?"1.0.2 本体修复完成":"独立升级 · 操作完成", result.Str("message") + "\n\n备份目录　" + result.Str("backup") +
          (repair || result["warnings"] == null ? "" : "\n\n" + Standalone.Lines(result, "warnings")) +
          (repair?"\n\n请重新打开地勤站，在「综合补丁」页点击「刷新本地状态」。":"\n\n请重新打开启动器后使用新版本。"), []);
        writing = false; Close(); return null;
    }
}
