using Microsoft.Win32;
namespace Wop;

sealed partial class Shell
{
    async Task<string?> CenterAction(OpenWt ctx, Command c, CancellationToken token,string? folder=null)
    {
        var hub = ctx.Center;
        ctx.Available();
        void Report(string s, int n) => Progress(s, n, !writing);
        if(c.Action=="hubR5"){
            Require(!waitingStart&&Fixes.Supported(ctx),"请选择 OpenWT 1.0.2，退出游戏后再试。");
            if(folder==null){
                var picker=new OpenFileDialog {Title="选择陆战 AI 2.3.0 R5 原包",Filter="离线测试包|*.zip"};
                if(picker.ShowDialog(this)!=true)return null;
                folder=picker.FileName;
            }
            Progress("核对离线签名、综合补丁和已有 AI");
            try{return await LocalR5.Install(ctx,folder,Ask,()=>{writing=true;Progress("正在备份并安装陆战 AI");},token);}
            finally{updates.Clear();hints.Clear();await hub.Diagnose(ctx);await Scan();}
        }
        if ((c.Action=="hubBuiltinAi" || c.Action=="hubInstall" && c.Value==SignedIndex.Fire) &&
            await FinishAiRemoval(ctx,token,false) is string handled)return handled;
        if (c.Action=="hubBuiltinAi")
        {
            Require(c.Value==null && c.Id==null && !waitingStart && ctx.Manifest.Str("buildId")==Standalone.Target,"当前无法切换陆战 AI。");
            ExistingPair.RequireMutable(ctx);
            Progress("核对内置陆战 AI");
            await hub.Diagnose(ctx);
            var current=hub.Pair;
            Require(current.Flag("ok"),"请先在下载中心检查陆战 AI。");
            string action="";
            if (!current.Flag("paired"))
            {
                Require(c.On && !current.Str("version").StartsWith("2.",StringComparison.Ordinal),"请刷新陆战 AI 状态。");
                action=await InstallFire(ctx,FireInstall.Builtin(),token);
                if(!hub.Pair.Flag("paired"))return action;
                if(hub.Pair.Flag("enabled"))return action;
            }
            Require(hub.Pair.Str("version")=="1.3.1" && hub.Pair.Flag("canRollback") && hub.Pair.Flag("enabled")!=c.On,
                "陆战 AI 状态已变化，请刷新。");
            ExistingPair.RequireMutable(ctx);
            writing=true;
            var result=await ApplyOpen(ctx,c.On?"enable":"disable",[SignedIndex.Fire]);
            await hub.Diagnose(ctx);
            return result??action;
        }
        if (c.Action is "hubPin" or "hubIgnore")
        {
            hub.SetRule(ctx, c.Id!, c.Action == "hubPin" ? "pin" : "ignore"); return "已保存本目录的版本偏好";
        }
        if (c.Action == "hubStatus")
        {
            if (Fixes.Supported(ctx))
            {
                Progress("读取版本补丁状态");
                await ctx.Fixes.Refresh(ctx);
            }
            Progress("核对原生加载清单及火控配套状态");
            await hub.Diagnose(ctx); return null;
        }
        if (c.Action is "hubOffline" or "hubOnline")
        {
            if (c.Action == "hubOffline"&&folder==null)
            {
                var picker = new OpenFolderDialog { Title = "选择包含 catalog.json、catalog.json.sig 和模组 ZIP 的目录" };
                if (picker.ShowDialog(this) != true) return null;
                folder = picker.FolderName;
            }
            try { await hub.Source.Load(folder, Report, token); }
            catch when (hub.Source.Index == null) { return hub.Source.Status; }
            Progress("检查已安装模组和适配器");
            await hub.Diagnose(ctx);
            return "已通过签名校验，共 " + hub.Source.Index!.Mods.Length + " 项";
        }
        if (c.Action == "hubExplain")
        {
            Progress("读取原生模组诊断");
            await hub.Diagnose(ctx);
            var detail = await ModDiagnostics.Report(ctx, c.Id!);
            await Ask("状态诊断 · " + c.Id, detail, []);
            return null;
        }
        string message;
        if(c.Action=="hubAi")message=await TrialAi.Toggle(ctx,c);
        else if(c.Action=="hubPatchToggle")message=await hub.SwitchPatch(ctx,c.Id!,Ask);
        else if (c.Action is "hubInstall" or "hubPatchInstall")
        {
            message = await hub.Install(ctx, (c.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries), Ask, Report, () => writing = true, token,c.Action=="hubPatchInstall");
        }
        else if (c.Action == "hubUndo")
        {
            Progress("核验回退记录");
            message = await hub.Undo(ctx, c.Id!, Ask);
        }
        else throw new InvalidOperationException("不支持的目录操作");
        updates.Clear(); hints.Clear(); Progress("刷新模组状态");
        await hub.Diagnose(ctx); await Scan();
        return message;
    }
}
static class ModDiagnostics
{
    // This is the same activation report used by the API 2 mods.explain endpoint.
    // Use inventory preview rather than creating a runtime session or rewriting registry.json.
    const string ReportCode = """
import sys,json
from pathlib import Path
root=Path.cwd()
sys.path.insert(0,str(root))
from core.mod_activation import explain
import mod_manager as manager
doc=manager.manage(root,_inventory=True)['registry']
print(json.dumps(explain(doc,sys.argv[1]),ensure_ascii=False))
""";
    public static async Task<string> Report(OpenWt ctx, string id)
    {
        Require(SignedIndex.ValidId(id), "模组 ID 不受支持");
        var row = ctx.Library.Rows("mods").FirstOrDefault(m => m.Str("id") == id);
        var text = new StringBuilder();
        text.AppendLine("本体构建　" + ctx.Manifest.Str("buildId"));
        if (id == SignedIndex.Fire && ctx.Center.Pair is JsonObject pair)
        {
            text.AppendLine("配套检查　" + pair.Str("message"));
            text.AppendLine("配套状态　" + pair.Str("state") + "　合成缓存　" + pair.Str("composition"));
            text.AppendLine(pair.Flag("canRollback") || CatalogCenter.HistoryUndo(pair) ? "已核对回退记录" : "当前不能自动回退");
        }
        if (ctx.Center.Pair?.Str("rollbackReason") is { Length: > 0 } reason && id == SignedIndex.Fire) text.AppendLine("回退限制　" + reason);
        if (row != null)
        {
            text.AppendLine("本地版本　" + row.Str("version") + "　" + (row.Flag("enabled") ? "已启用" : "已停用"));
            if (row.Str("error") != "") text.AppendLine(row.Str("error"));
            if (row.Str("scope") == "normal") try
                {
                    var start = new ProcessStartInfo(ctx.At("runtime/python/python.exe"))
                    {
                        WorkingDirectory = ctx.Root,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8
                    };
                    foreach (var arg in new[] { "-I", "-B", "-X", "utf8", "-c", ReportCode, id }) start.ArgumentList.Add(arg);
                    using var process = Process.Start(start)!;
                    var err = process.StandardError.ReadToEndAsync();
                    string raw = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync(); await err;
                    var report = Parse<JsonObject>(raw);
                    text.AppendLine(report.Flag("active") ? "原生加载清单已选中" : "原生加载清单未选中");
                    foreach (var key in new[] { "reason", "suspended", "effective", "error" }) if (report.Str(key) is not ("" or "{}" or "[]")) text.AppendLine(key + "　" + report.Str(key));
                }
                catch { text.AppendLine("原生 mods.explain 不可用，请检查当前构建及依赖。"); }
        }
        else text.AppendLine("本地模组库未识别到此项。");
        text.AppendLine("原生选中不代表已在对局中生效。请在下一次启动后核对实际效果。");
        return text.ToString();
    }
}
