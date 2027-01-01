// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class OpenWt
{
    // Presentation only. Neither a cached result nor a WebView command is a write permit.
    public bool CleanupAvailable { get; private set; }
    public const string OrphanNote="AI 模组包已被移除，地勤站还留有配套文件。";
    public async Task<JsonObject?> ProbeCleanup(bool explicitRequest=false)
    {
        CleanupAvailable=false;
        CleanupFailure=null;
        try
        {
            if(!ExistingPair.MissingTrial(this))return null;
            var plan=await PairBridge.Run(this,"preview-cleanup");
            CleanupAvailable=true;
            return plan;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException) {
            CleanupFailure=EnvironmentCheck.Failure(ex,"配套卸载预检");
            if(explicitRequest)throw new IOException(CleanupFailure);
            return null;
        }
    }

    public async Task<string?> CompleteAiRemoval(bool direct,
        Func<string,string,string[],Task<int>> ask,Action<string> progress,Action check,CancellationToken ct)
    {
        var plan=await ProbeCleanup(direct);
        if(plan==null)return null;
        const string cancel="已取消，未更改任何文件。";
        if(!direct)
        {
            if(await ask("陆战 AI 卸载未完成",OrphanNote+"\n查看预览后再决定是否清理。",["查看卸载预览"])!=0)return cancel;
            check();
            ct.ThrowIfCancellationRequested();
            plan=await ProbeCleanup(true);
            Require(plan!=null,"配套状态已变化，请刷新。");
        }
        string info="仅移除陆战 AI 2.1.3 的残留配套，保留其他模组和设置。\n完成后可重新安装 AI。\n"+
            "core/wop_firecontrol.py\nbackend/task_actor_roster.py\ncore/session_composer.py\n"+plan!.Str("message");
        if(await ask("完成卸载 · 陆战 AI",info,["确认卸载"])!=0)return cancel;
        check();
        ct.ThrowIfCancellationRequested();
        Available();
        progress("正在完成陆战 AI 卸载");
        CleanupAvailable=false;
        Visits.Dirty();
        Center.ClearPair();
        await PairBridge.Run(this,"cleanup",token:plan.Str("token"));
        progress("核对配套与综合补丁");
        await Fixes.RequireTrialBase(this);
        Require(!ExistingPair.Present(this),"仍检测到陆战 AI 配套，请重新检查。");
        return "已完成卸载，其他模组已保留。需要时可重新安装陆战 AI。";
    }
}

sealed partial class Shell
{
    async Task<string?> FinishAiRemoval(OpenWt ctx,CancellationToken ct,bool direct)
    {
        if(!direct)
        {
            try { if(!ExistingPair.MissingTrial(ctx))return null; }
            catch(Exception ex) when(ex is not OutOfMemoryException){
                ctx.CleanupFailure=EnvironmentCheck.Failure(ex,"检查 AI 安装记录");
                return null; // continue strict validation
            }
        }
        void Check()
        {
            Require(IsLoaded && ctx==open && !waitingStart && !ctx.Hq.Pending(ctx),"请先结束当前任务，再重新检查。");
            ctx.Available();
        }
        Check();
        Progress("核对陆战 AI 配套");
        var previous=writing;
        try
        {
            var result=await ctx.CompleteAiRemoval(direct,Ask,s=>{writing=true;Progress(s);},Check,ct);
            if(result!=null&&!ctx.CleanupAvailable)
            {
                updates.Clear();hints.Clear();
                await Scan();
                await ctx.Center.ReadPair(ctx);
            }
            if(direct&&result==null)await Scan();
            return result;
        }
        finally {writing=previous;}
    }
}
