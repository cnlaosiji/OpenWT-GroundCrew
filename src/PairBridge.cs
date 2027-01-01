namespace Wop;

static class PairBridge
{
    static readonly JsonObject Pins = Parse<JsonObject>(Resource("pair.pins.json"));
    public static bool Supports(Offer item) => TrialAi.Supports(item) || item.Id==SignedIndex.Fire && item.Kind=="paired" && item.Adapter!=null && item.BuildId == Pins.Str("buildId") && item.Version == Pins.Str("version")
        && item.Assets().All(file => Pins["artifacts"].Str(file.File) == file.Sha256);

    public static bool Protected(string id) => CI.Equals(id, SignedIndex.Fire) || CI.Equals(id, "wop.fc.zip") || CI.Equals(id, "wop.fc.adapter.zip") ||
        CI.Equals(id, "@source:wop.fc.zip") || CI.Equals(id, "@source:wop.fc");
    public static bool Recovery(OpenWt ctx)
    {
        try
        {
            var marker = Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"), 8192));
            return marker.Str("owner") == "groundcrew/wop.fc" && CI.Equals(marker.Str("root"), ctx.Root);
        }
        catch { return false; }
    }
    // The pinned service has separately checked whether the selection is
    // safe to launch. This does not authorize a rollback or a settings write.
    internal static bool AllowsLaunch(JsonObject r) =>
        r.Flag("ok") && r.Str("id")==SignedIndex.Fire && r.Flag("paired") && r.Flag("installed") &&
        r.Flag("launchAllowed") && (r.Flag("canRollback") || r.Flag("selectionVerified")) &&
        r.Str("state") is "pending" or "ready" or "disabled";

    public static async Task<JsonObject> Run(OpenWt ctx, string op, string? packages = null, string? token = null, Offer? trialOffer = null, LaunchDiagnostics? diagnostic = null)
    {
        bool env=op is "diagnose" or "preview-repair" or "repair" or "preview-undo-repair" or "undo-repair";
        if(env)Require(packages==null && trialOffer==null && diagnostic==null &&
            (op is "repair" or "undo-repair" ? Sha(token) : token==null),"无效的环境修复请求。");
        Require(env || op is "status" or "prelaunch" or "preflight" or "install" or "preview-rollback" or "rollback" or "recover" or "preview-cleanup" or "cleanup", "无效的配套操作");
        if (op == "recover") Require(Recovery(ctx), "未发现属于本程序的火控事务");
        ctx.Available(op == "recover");
        var installing = op is "preflight" or "install";
        bool trial = env || (installing ? trialOffer != null : op=="recover"
            ? Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"),8192)).Str("version") is TrialAi.Version or "2.1.1" or "2.1.2"
            : TrialAi.Current(ctx));
        Require(trialOffer==null || installing && TrialAi.Supports(trialOffer),"测试版安装参数无效。");
        var cleanup=op is "preview-cleanup" or "cleanup";
        if(cleanup){
            Require(trial && packages==null && (op=="cleanup"?token!=null:token==null),"无效的配套清理请求。");
            ExistingPair.RequireCleanupIdentity(ctx);
        }
        if (trial)
        {
            if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.Patch;
            await ctx.Fixes.RequireTrialBase(ctx,op=="recover");
            if (installing)
            {
                Require(packages!=null && Directory.EnumerateFileSystemEntries(packages).Select(Path.GetFileName).ToHashSet().SetEquals(["wop.fc.zip","wop.fc.adapter.zip"]),"测试版安装文件不完整。");
                foreach (var a in trialOffer!.Assets()) SignedIndex.VerifyFile(Inside(packages!,a.File),a);
                if (ExistingPair.Present(ctx)) Require(TrialAi.Prior(ExistingPair.Validate(ctx).Str("version")),ExistingPair.Message);
            }
            else if(cleanup) ExistingPair.RequireCleanupIdentity(ctx);
            else if (!env && op!="recover")
            {
                if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.Identity;
                var checkedVersion=TrialAi.VerifyCurrent(ctx);
                diagnostic?.VerifiedAi(checkedVersion);
            }
        }
        else if(ExistingPair.Present(ctx))
        {
            Require(op=="status",ExistingPair.Message);
            return ExistingPair.Validate(ctx);
        }
        if(!trial && op=="recover") Require(!Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"),8192)).Str("version").StartsWith("2.",StringComparison.Ordinal),ExistingPair.Message);
        var verified=trial?new Dictionary<string,string>():op=="recover"?await Fixes.RecoveryOverlay(ctx):await Fixes.VerifiedOverlay(ctx);
        if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.StageTools;
        using var temp = new PrivateStage();
        var files = new List<FileStream>();
        try
        {
            if (trial) TrialAi.Stage(temp,files);
            else foreach (var name in new[] { "pair.py", "layout.py", "bridge.py", "pins.json" })
            {
                var dst = temp.PathFor(name);
                using var source = typeof(PairBridge).Assembly.GetManifestResourceStream("pair." + name) ?? throw new IOException("缺少内嵌配套工具 " + name);
                var f = new FileStream(dst, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                files.Add(f); Fixes.StageHelper(name,source,f,verified); f.Flush(true);
            }
            using var manager=env?File.OpenRead(ctx.At(OpenWt.ModTool)):null;
            if(env)Require(Convert.ToHexStringLower(SHA256.HashData(manager!))==ExistingPair.ManagerSha,"原生模组工具未通过核验。");
            using var runtime=File.OpenRead(ctx.At("runtime/python/python.exe"));
            if (trial) Require(Convert.ToHexStringLower(SHA256.HashData(runtime))==TrialAi.Python,"陆战 AI 运行环境已变化。");
            ctx.Available(op=="recover");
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
            foreach (var arg in new[] { "-I", "-B", "-X", "utf8", temp.PathFor("pair.py"), op, "--root", ctx.Root }) start.ArgumentList.Add(arg);
            if (packages != null) { start.ArgumentList.Add("--packages"); start.ArgumentList.Add(packages); }
            if (token != null) { Require(Sha(token), "无效的操作令牌"); start.ArgumentList.Add("--token"); start.ArgumentList.Add(token); }
            if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.Service;
            using var process = Process.Start(start) ?? throw new IOException("配套工具无法启动");
            var errors = process.StandardError.ReadToEndAsync();
            var output = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync();
            var error = await errors;
            if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.ServiceResult;
            Require(output.Length > 0, "配套工具未返回结果 " + error[..Math.Min(error.Length, 360)]);
            var result = Parse<JsonObject>(output);
            if(env){
                if(process.ExitCode!=0 || !result.Flag("ok"))throw new EnvRefusal(result.Str("reasonCode"));
                Require(result.Str("state")==op && result.Str("id")==SignedIndex.Fire && result.Str("version")==TrialAi.Version && result.Str("buildId")==Standalone.Target,"环境检查响应不匹配。");
                if(op is "preview-repair" or "preview-undo-repair")
                    Require(Sha(result.Str("token")) && result["changed"] is JsonArray {Count:>0},"环境预览不完整。");
                if(op is "repair" or "undo-repair")Require(result.Str("result")=="applied","修复结果未核实。");
                return result;
            }
            diagnostic?.ServiceResult(result);
            if (op != "status") Require(process.ExitCode == 0 && result.Flag("ok"), result.Str("error") + " " + result.Str("message"));
            if(cleanup){
                Require(result.Str("state")==op && (op=="preview-cleanup"?Sha(result.Str("token")):result.Str("result")=="applied"),
                    "未能核对陆战 AI 卸载结果，请刷新后检查。");
                return result;
            }
            if (trial && result.Flag("ok") && op!="recover")
            {
                string expected = op is "status" or "prelaunch" ? ExistingPair.Validate(ctx).Str("version") : TrialAi.Version;
                Require(result.Str("version")==expected && result.Str("buildId")==Standalone.Target,"AI 服务版本不匹配。");
                if(op is "status" or "prelaunch" or "install") TrialAi.VerifyCurrent(ctx);
                if(op=="prelaunch") Require(AllowsLaunch(result),"陆战 AI 尚未就绪。");
            }
            if(op is "install" or "rollback" or "recover" && Fixes.Supported(ctx))await ctx.Fixes.Refresh(ctx,true);
            return result;
        }
        finally { foreach (var f in files) f.Dispose(); }
    }
}
sealed class PrivateStage : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("GroundCrew-");
    public string Root => dir.FullName;
    public string PathFor(string name) => Inside(Root, name);
    public void Dispose()
    {
        try { Plain(Root); foreach (var f in dir.EnumerateFiles()) { Plain(f.FullName); f.Delete(); } dir.Delete(); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
