// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;
using static EnvironmentCheck;

sealed partial class OpenWt
{
    internal EnvironmentReport? RepairReport {get;private set;}
    internal bool EnvironmentChanged {get;private set;}
    internal string? CleanupFailure {get;set;}
    internal string EnvironmentLog()=>
        (CleanupFailure==null?"":"\n"+CleanupFailure+"\n")+
        (RepairReport==null?"":"\n环境修复记录\n"+RepairReport.Title+"\n"+RepairReport.Summary+"\n"+RepairReport.Details+"\n");

    // Only the pinned service may authorize a preview. The WebView never supplies the token or paths.
    internal async Task InspectEnvironment(bool undo,Func<string,string,string[],Task<int>> ask,
        Action<string> progress,Action check,CancellationToken ct)
    {
        RepairReport=null;EnvironmentChanged=false;
        var trace=new List<string>{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz")};
        string stage="检查环境";
        bool attempted=false,applied=false,canUndo=false;
        void Finish(string title,string message,bool recovery=false)
            =>RepairReport=new(title,message,string.Join("\n",trace.Distinct()),canUndo&&!recovery,recovery);
        void Step(string label){
            stage=label;ct.ThrowIfCancellationRequested();check();Available();progress(label);
        }
        try{
            if(Blocked){
                Finish("有未完成的操作","请先恢复中断事务，再检查环境。",true);return;
            }
            if(!Fixes.Supported(this)){Finish("版本不适用","请先选择 OpenWT 1.0.2 对应的游戏目录。");return;}
            Step("检查陆战 AI 和原生模组记录");
            var missing=Missing(Root);
            trace.AddRange(missing.Select(x=>"检查时未找到 "+x));
            var doc=await PairBridge.Run(this,"diagnose");
            string code=Code(doc.Str("reasonCode"));
            var issues=Details(doc);
            trace.Add("诊断 "+code+" · "+Why(code));
            trace.AddRange(issues);
            canUndo=doc.Flag("canUndo");
            var repairable=doc.Flag("canRepair") && code is "env_baseline" or "env_orphan" or "env_registry" or "env_quarantine";
            if(undo&&!canUndo){
                Finish("无法撤回","未找到与当前文件一致的修复备份。未改动文件。");return;
            }
            if(!undo&&!repairable){
                bool normal=code is "env_clean" or "env_intact";
                string detail=normal?"":string.Join("，",issues.Take(2));
                Finish(normal?"无需修复":"暂不能自动修复",Why(code)+(detail==""?"":"\n"+detail)+"\n"+Next(code));return;
            }
            string op=undo?"undo-repair":"repair";
            Step(undo?"核对修复备份":"预览修复范围");
            var plan=await PairBridge.Run(this,"preview-"+op);
            Require(plan.Str("reasonCode")== (undo?"env_undo":code),"环境状态发生变化。");
            var targets=Changes(plan);
            bool movesAi=targets.Contains(Pack);
            Require(undo || movesAi==(code=="env_quarantine"),"主包处理范围不一致。");
            Require(undo || code!="env_registry" || targets.All(t=>t is Registry or Config),"登记修复范围不一致。");
            trace.Add("预览 "+plan.Str("reasonCode"));
            trace.AddRange(targets.Select(t=>"涉及 "+t));
            string intro=undo?Why("env_undo"):Why(code);
            if(!undo&&missing.FirstOrDefault(p=>p is Receipt or Intent or Registry or Config) is {} file)
                intro+=" 未找到 "+Label(file)+"。";
            string effect=undo?(movesAi?"将从备份还原 AI 主包和相关文件。":"仅还原本次备份涉及的文件。"):
                movesAi?"先备份，再移出陆战 AI 2.1.3 主包并还原配套。可撤回，继续使用需重新安装 AI。":
                code=="env_registry"?"先备份，再恢复模组登记，保留现有 AI 和开关。":
                "先备份，再恢复 0.1.8 核心文件，清理残留 AI 配套。";
            string action=undo?"确认撤回":"确认修复";
            var text=intro+"\n"+effect+"\n保留其他模组，不自动安装或启动游戏。\n"+string.Join("\n",trace);
            if(await ask(undo?"撤回上次环境修复":"环境修复预览",text,[action])!=0){
                Finish("已取消","未改动文件。");return;
            }
            Step(undo?"正在撤回修复":"正在备份并修复");
            attempted=true;
            await PairBridge.Run(this,op,token:plan.Str("token"));
            applied=true;EnvironmentChanged=true;canUndo=false;
            Visits.Dirty();Center.ClearPair();CleanupAvailable=false;CleanupFailure=null;
            trace.Add("提交已完成");
            Step("复查补丁、AI 配套和模组状态");
            var post=await PairBridge.Run(this,"diagnose");
            canUndo=post.Flag("canUndo");
            string postCode=Code(post.Str("reasonCode"));
            trace.Add("复查 "+postCode+" · "+Why(postCode));
            trace.AddRange(Details(post));
            if(undo){
                Finish("已撤回修复","已恢复修复前的状态。\n"+Why(postCode));return;
            }
            Require(postCode is "env_intact" or "env_clean","配套复查未通过。");
            if(ExistingPair.Present(this))await ExistingPair.BeforeLaunch(this);
            var library=await Tool(ModTool,["library"]);
            Require(library.Flag("ok")&&!library.Rows("mods").Any(m=>m.Str("error")!=""||m.Flag("missing")),"模组库仍有异常。");
            trace.Add("0.1.8、配套与模组库复查通过");
            Finish("环境修复完成",movesAi?"已备份并移出陆战 AI 2.1.3，配套复查通过。如需继续使用，请重新安装。":code=="env_registry"?"模组登记已恢复，启动前复查通过。":"已清理 AI 残留配套，启动前复查通过。需要时可重新安装陆战 AI。");
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){
            var reason=Failure(ex,stage);
            trace.Add(reason);
            bool pending=Blocked;
            var heading=pending?"需要恢复中断事务":applied?"已提交，复查未通过":attempted?"未能确认修复结果":"无法完成环境检查";
            var message=pending?"请先恢复中断事务，再重新检查。":applied?"请先不要启动游戏，核对详情并导出日志。":
                attempted?"请重新检查当前状态，不要手动删除文件。":"未写入修复。请核对游戏目录或导出日志。";
            Finish(heading,reason+"\n"+message,pending);
        }
    }
}
sealed partial class Shell
{
    async Task RepairEnvironment(OpenWt ctx,bool undo,CancellationToken ct)
    {
        void Check()=>Require(IsLoaded && ctx==open && !waitingStart && launch==null,"当前环境不可操作。");
        await ctx.InspectEnvironment(undo,Ask,s=>Progress(s),Check,ct);
        if(IsLoaded&&open==ctx){
            state=ctx.Info();
            if(ctx.EnvironmentChanged&&!ctx.Blocked&&!ctx.OfficialBusy){
                updates.Clear();hints.Clear();
                try{await Scan();}catch(Exception){ctx.Visits.Dirty();}
            }
        }
    }
}
