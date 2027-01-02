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

    internal static string[] VisualIds(JsonObject result)
    {
        string[] ReadIds(string key)=>result[key]!.AsArray().Select(n=>n?.GetValue<string>()??"").ToArray();
        var ids=ReadIds("resourceIds");
        var tanks=ReadIds("vehicleIds");
        var native=ReadIds("nativeIds");
        var waiting=ReadIds("waitingIds");
        if(native.Length+waiting.Length>0){
            var all=native.Concat(waiting).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            Require(ids.Length+tanks.Length==0 && all.Length<=32 && all.Distinct().Count()==all.Length &&
                all.All(id=>Regex.IsMatch(id,@"\A[a-z0-9][a-z0-9_.-]{0,63}\z") &&
                    !id.StartsWith("live_",StringComparison.Ordinal) && !Protected(id) && id!=Station.NoticeId && id!="core") &&
                native.SequenceEqual(native.OrderBy(x=>x,StringComparer.Ordinal)) && waiting.SequenceEqual(waiting.OrderBy(x=>x,StringComparer.Ordinal)),
                "原生模组清单异常。");
            return all;
        }
        Require(tanks.Length<=16 && tanks.All(id=>Regex.IsMatch(id,@"\A[a-z0-9][a-z0-9_.-]{0,63}\z") &&
            !id.StartsWith("live_",StringComparison.Ordinal) && !Protected(id) && id!=Station.NoticeId && id!="core") &&
            tanks.SequenceEqual(tanks.Distinct().OrderBy(x=>x,StringComparer.Ordinal)),"载具清单不符合预览要求。");
        Require(ids.Length+tanks.Length is >0 and <=48 && ids.All(id=>Regex.IsMatch(id,@"\Alive_(sight|skin)_[0-9a-f]{20}\z")) &&
            ids.SequenceEqual(ids.Distinct().OrderBy(x=>x,StringComparer.Ordinal)),"资源清单不符合预览要求。");
        return ids.Concat(tanks).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
    }

    public static async Task<JsonObject> Run(OpenWt ctx, string op, string? packages = null, string? token = null, Offer? trialOffer = null, LaunchDiagnostics? diagnostic = null, bool reviewSelection=false,LocalR5? local=null)
    {
        bool env=op is "diagnose" or "preview-repair" or "repair" or "preview-undo-repair" or "undo-repair";
        if(env)Require(packages==null && trialOffer==null && diagnostic==null &&
            (op is "repair" or "undo-repair" ? Sha(token) : token==null),"无效的环境修复请求。");
        bool sightGate=op is "preview-launch" or "confirm-launch";
        Require(!reviewSelection||op=="prelaunch","无效的启动检查。");
        Require(env || sightGate || op is "status" or "prelaunch" or "preflight" or "install" or "preview-rollback" or "rollback" or "recover" or "preview-cleanup" or "cleanup", "无效的配套操作");
        if (op == "recover") Require(Recovery(ctx), "未发现属于本程序的火控事务");
        ctx.Available(op == "recover");
        var installing = op is "preflight" or "install";
        Require(local==null||installing&&trialOffer==null&&packages!=null,"离线试装参数异常。");
        bool r5=installing ? local!=null : op=="recover" ? Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"),8192)).Str("version")==LocalR5.Version : LocalR5.Current(ctx);
        if(local!=null)trialOffer=local.Item;
        var trialVersion=r5?LocalR5.Version:TrialAi.Version;
        bool trial = r5 || env || (installing ? trialOffer != null : op=="recover"
            ? Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"),8192)).Str("version") is TrialAi.Version or "2.1.1" or "2.1.2"
            : TrialAi.Current(ctx));
        Require(trialOffer==null || installing && (local!=null||TrialAi.Supports(trialOffer)),"测试版安装参数无效。");
        if(sightGate)Require(trial && packages==null && trialOffer==null &&
            (op=="confirm-launch"?Sha(token):token==null),"无效的单次确认。");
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
                if (ExistingPair.Present(ctx)) Require(r5 ? ExistingPair.Validate(ctx).Str("version")==TrialAi.Version : TrialAi.Prior(ExistingPair.Validate(ctx).Str("version")),ExistingPair.Message);
            }
            else if(cleanup) ExistingPair.RequireCleanupIdentity(ctx);
            else if (!env && op!="recover")
            {
                if(diagnostic!=null) diagnostic.Part=LaunchDiagnostics.PairPart.Identity;
                var checkedVersion=TrialAi.VerifyCurrent(ctx);
                if(sightGate)Require(checkedVersion==trialVersion,"配套版本不匹配。");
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
            if (trial) TrialAi.Stage(temp,files,r5);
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
                Require(result.Str("state")==op && result.Str("id")==SignedIndex.Fire && result.Str("version")==trialVersion && result.Str("buildId")==Standalone.Target,"环境检查响应不匹配。");
                if(op is "preview-repair" or "preview-undo-repair")
                    Require(Sha(result.Str("token")) && result["changed"] is JsonArray {Count:>0},"环境预览不完整。");
                if(op is "repair" or "undo-repair")Require(result.Str("result")=="applied","修复结果未核实。");
                return result;
            }
            // A typed refusal only authorizes a new read-only proof request, never a launch.
            if(reviewSelection && trial && process.ExitCode==1 && result["ok"]?.GetValue<bool>()==false &&
                result.Str("id")==SignedIndex.Fire && result.Str("reasonCode")=="selection" &&
                result["launchAllowed"]?.GetValue<bool>()==false && result.Str("state")=="invalid_data" && result.Str("code")=="invalid_data" &&
                result.Str("errorCode")=="invalid_data" && TrialAi.VerifyCurrent(ctx)==trialVersion)
                return await Run(ctx,"preview-launch",diagnostic:diagnostic);
            diagnostic?.ServiceResult(result);
            if (op != "status") Require(process.ExitCode == 0 && result.Flag("ok"), result.Str("error") + " " + result.Str("message"));
            if(cleanup){
                Require(result.Str("state")==op && (op=="preview-cleanup"?Sha(result.Str("token")):result.Str("result")=="applied"),
                    "未能核对陆战 AI 卸载结果，请刷新后检查。");
                return result;
            }
            if (trial && result.Flag("ok") && op!="recover")
            {
                string expected = op is "status" or "prelaunch" ? ExistingPair.Validate(ctx).Str("version") : trialVersion;
                Require(result.Str("version")==expected && result.Str("buildId")==Standalone.Target,"AI 服务版本不匹配。");
                if(op is "status" or "prelaunch" or "install") TrialAi.VerifyCurrent(ctx);
                if(op=="prelaunch")Require(AllowsLaunch(result),"陆战 AI 尚未就绪。");
                if(result.Flag("historyRollback") && op is "preview-rollback" or "rollback")
                    Require(result.Str("baseline")=="clean" && !result.Flag("installed") && !result.Flag("paired") &&
                            result.Str("operation")=="rollback" && result["changed"] is JsonArray {Count:>0} &&
                            (op=="preview-rollback"?Sha(result.Str("token")):result.Str("result")=="applied"),"未能确认空库回退结果。");
                if(sightGate){
                    _=VisualIds(result);
                    Require(TrialAi.VerifyCurrent(ctx)==trialVersion && result.Str("id")==SignedIndex.Fire &&
                        result.Flag("installed") && result.Flag("enabled") && result.Flag("paired") && result.Flag("active") &&
                        result.Flag("nativeActive") && result.Str("launchProof")=="independent_visuals" &&
                        result.Str("reasonCode")=="independent_visuals" && result["canRollback"]?.GetValue<bool>()==false,
                        "未能确认自定义资源与陆战 AI 的组合。");
                    if(op=="preview-launch")
                        Require(result.Str("state")==op && result["selectionVerified"]?.GetValue<bool>()==false && result["launchAllowed"]?.GetValue<bool>()==false &&
                            Sha(result.Str("token")),
                            "资源启动预览未通过。");
                    else Require(result.Str("launchProof")=="independent_visuals" && result.Flag("selectionVerified") &&
                        AllowsLaunch(result),"当前组合未获本次启动许可。");
                }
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
