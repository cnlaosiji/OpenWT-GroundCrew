// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Identification only. No private policy, adapter, package or distribution URL.
static class ExistingPair
{
    internal const string ManagerSha="b47470be3ee67bcfca2c9ba265682f9bdcc9c0e4c42b2d59dad14810c22d6ec2";
    internal const string Message = "已保留现有陆战 AI 配套。请用原配套启动器管理。";
    const string Receipt="work/groundcrew-wop.fc/installed.json", Mod="Mod/wop.fc.zip",
        Helper="core/wop_firecontrol.py", Lineup="backend/task_actor_roster.py", Composer="core/session_composer.py";
    const string Invalid="陆战 AI 配套校验未通过。请用原配套启动器检查。";
    sealed record Signature(string Mod, string Helper, string Lineup);
    static readonly Dictionary<string,Signature> Known=new(StringComparer.Ordinal)
    {
        ["2.0.1"] = new("1c07871e1b52518c4610bee77d8e5b64f0068a1266b30314c48cac3aad415f32","206f72b6707ef3c1e1cf552fbd68a0b34c3d0cc898850d2c56e03fb751c3913e","b9d079e59752c10e8d2f8d0754f5cbb53d588a2f3bef5c0cab5b03f42edd2967"),
        ["2.1.0"] = new("4fa02a2f4cf9b773e53d10cf496534d8f38514fffdac7997ee4d1c5c4cff36a3","3a95623a2bc862f0e86a8491357b9b292c65daf216fd18d6ff2497aceca63d03","d9d0ddf26a3ab3919514e624853ea5278250be03127117011cad2a7932f510ec"),
        ["2.1.1"] = new("f0e61b306a6d64bfe4ae070dbd3b5ce76811664d374535d27feb4494fbaa4d71","8785ca0200107a44fe211ae8ca3fc41c0eb51539be6c55da853b780335fa2230","6e943f287fb5a452b0e6893ea69d303beefefa0d90de6f66f3d3f7dda1d07476"),
        ["2.1.2"] = new("3bd06453489542d8c737ffbe7f17129385fac97a0f2e7cc5df028f0558e4d6b3","f233017bfc4205101d1c790e78dc6b2e1a56c2157e8a367db0cec6813bbd8d10","95af78f942037ce32c64cf27885426f349041b5933e10cf742a1d9ab8e847426"),
        [LocalR5.Version] = new(LocalR5.MainSha,"2a2eadbd145e6f41d9ece15785560e5c5b0828c280b32dbe3bfda704bd92171b","11942c2ac167f3fb6e296f70a5997daa01719ef231ce2c67b2afe54654188621"),
        ["2.1.3"] = new("fd0fd18513b7b9f9c0fdafe3b3017b6c3e2263237e3ba4eaa164a76b826c4bf5","b1b4b6ac5a80320feeb7c127b21e8005bf8268922b1d9e949acd93bf7004b81c","f08eff1a1b8804887261de7a55c353de0e4e9ceb94e2750df4ba2f109a57d223"),
    };
    static string? Fingerprint(OpenWt ctx,string name)
    {
        var path=ctx.At(name);
        if (!File.Exists(path)) return null;
        Plain(path);
        Require(new FileInfo(path).Length <= 128L*1024*1024, Invalid);
        return Hash(path);
    }
    static JsonObject Record(OpenWt ctx,string file) =>
        JsonNode.Parse(TextFile(ctx.At(file),8192),null,new JsonDocumentOptions{AllowDuplicateProperties=false,MaxDepth=8})!.AsObject();
    public static bool Present(OpenWt ctx)
    {
        if(!Fixes.Supported(ctx))return false;
        if(File.Exists(ctx.At(Receipt)) && Record(ctx,Receipt).Str("version").StartsWith("2.",StringComparison.Ordinal))return true;
        var helper=Fingerprint(ctx,Helper);
        if(helper=="34ab3d8f47fad12dc3d9cf1f9399d2c959682889d0351b3abd66a9a3a00d0276" || Known.Values.Any(x=>x.Helper==helper))return true;
        var mod=Fingerprint(ctx,Mod);
        if(mod=="bf9c22457863a3977fdb5a4b0e97b2ede51c5039493274082653fafc91af6301" || Known.Values.Any(x=>x.Mod==mod))return true;
        var roster=Fingerprint(ctx,Lineup);
        return roster!="b9d079e59752c10e8d2f8d0754f5cbb53d588a2f3bef5c0cab5b03f42edd2967" && Known.Values.Any(x=>x.Lineup==roster);
    }
    internal static void RequireMutable(OpenWt ctx) => Require(!Present(ctx), Message);
    internal static bool MissingTrial(OpenWt ctx)
    {
        if(!Fixes.Supported(ctx)||!File.Exists(ctx.At(Receipt))||File.Exists(ctx.At(Mod)))return false;
        Plain(ctx.At("Mod"));
        try { _=File.GetAttributes(ctx.At(Mod)); return false; }
        catch(FileNotFoundException) { return Record(ctx,Receipt).Str("version")==TrialAi.Version; }
    }
    internal static void RequireCleanupIdentity(OpenWt ctx)
    {
        Require(MissingTrial(ctx)&&Identity(ctx,true)==TrialAi.Version,Invalid);
    }
    static string Identity(OpenWt ctx,bool cleanup)
    {
        ctx.Available();
        var rec=Record(ctx,Receipt);
        string ver=rec.Str("version"),id=rec.Str("id");
        Require(Fixes.Supported(ctx) && Known.ContainsKey(ver) && Regex.IsMatch(id,@"\A[0-9a-f]{32}\z") &&
            CI.Equals(rec.Str("root"),ctx.Root) && rec.Str("buildId")==Standalone.Target,Invalid);
        var pins=Known[ver];
        var tx=Record(ctx,"work/groundcrew-wop.fc/"+id+"/intent.json");
        var after=tx["after"]!;
        Require(tx.Str("owner")=="groundcrew/wop.fc" && tx.Str("operation")=="install" && tx.Str("id")==id &&
            tx.Str("version")==ver && CI.Equals(tx.Str("root"),ctx.Root) && tx.Str("build")==Standalone.Target &&
            after.Str(Receipt)==Fingerprint(ctx,Receipt) && JsonNode.DeepEquals(tx["before"],rec["before"]),Invalid);
        void Pin(string path,string hash,bool tracked=true)
        {
            Require(Fingerprint(ctx,path)==hash && (!tracked || (rec["installed"].Str(path)==hash && after.Str(path)==hash)),Invalid);
        }
        if(cleanup)
            Require(ver==TrialAi.Version && rec["installed"].Str(Mod)==pins.Mod && after.Str(Mod)==pins.Mod && MissingTrial(ctx),Invalid);
        else Pin(Mod,pins.Mod);
        Pin(Helper,pins.Helper);Pin(Lineup,pins.Lineup,ver!="2.0.1");
        Pin(OpenWt.ModTool,ManagerSha,false);
        Pin("runtime/python/python.exe","3adbbf2af609e206e3ca18cd55fc7c4b52f5c8bb8218dd99fd5a9e50d7a193cd",false);
        static bool Paired(string? h)=>h is "a451e0dda1d6225e5c550f8f7ef98f7466305c060be04b7f841b02788588917d" or "ffecb6d013d3a6536edd7f011a837b6134d03e7d27e30759b02b6d5dc3fe1aba" or "a2ed6664c869732c5a38049078db9c6e8d1b28b996c69723e94bfb1fc872572d" or "87aab97811d7b0cf09c50271fdebbf65733b2a88c978af75cdea25ae185ee763";
        Require(Paired(Fingerprint(ctx,Composer)) && Paired(after.Str(Composer)) && after.Str(Composer)==rec["installed"].Str(Composer),Invalid);
        return ver;
    }
    internal static JsonObject Validate(OpenWt ctx)
    {
        var ver=Identity(ctx,false);
        var registry=Parse<JsonObject>(TextFile(ctx.At("work/mod-runtime/registry.json"),16<<20));
        bool active=registry["loaded"]!.AsArray().Any(x=>x?.ToString()==SignedIndex.Fire);
        var row=registry.Rows("report").Single(x=>x.Str("id")==SignedIndex.Fire);
        Require(row.Str("version")==ver && row.Str("source")=="wop.fc.zip" && row.Flag("enabled")==active,Invalid);
        return new JsonObject { ["ok"]=true, ["id"]=SignedIndex.Fire, ["version"]=ver, ["state"]="protected",
            ["installed"]=true, ["enabled"]=active, ["active"]=active, ["paired"]=true, ["canRollback"]=false, ["message"]=Message };
    }
    internal static async Task BeforeLaunch(OpenWt ctx)
    {
        var run=ctx.Recent?.Stage==LaunchDiagnostics.Phase.Pair ? ctx.Recent : null;
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Detect;
        if (TrialAi.Current(ctx)) await PairBridge.Run(ctx,"prelaunch",diagnostic:run);
        await VerifySelection(ctx,run);
    }
    internal static async Task VerifySelection(OpenWt ctx,LaunchDiagnostics? run)
    {
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Identity;
        var state=Validate(ctx);
        run?.VerifiedAi(state.Str("version"));
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Patch;
        await ctx.Fixes.Refresh(ctx,true);
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Setup;
        ctx.Fixes.VerifyHistoricalState(state.Str("version"));
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Library;
        var library=await ctx.Tool(OpenWt.ModTool,["library"]);
        if(run!=null) run.Part=LaunchDiagnostics.PairPart.Compare;
        var rows=library.Rows("mods").Where(m=>m.Str("id")==SignedIndex.Fire && !m.Flag("missing")).ToArray();
        Require(library.Flag("ok") && rows.Length==1 && rows[0].Str("error")=="" &&
            rows[0].Str("source")=="wop.fc.zip" && rows[0].Str("version")==state.Str("version") &&
            rows[0].Flag("enabled")==state.Flag("enabled") && rows[0].Flag("active")==state.Flag("active") &&
            JsonNode.DeepEquals(state,Validate(ctx)),Invalid);
    }
}
