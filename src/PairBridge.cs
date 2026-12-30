namespace Wop;

static class PairBridge
{
    static readonly JsonObject Pins = Parse<JsonObject>(Resource("pair.pins.json"));
    public static bool Supports(Offer item) => item.Id==SignedIndex.Fire && item.Kind=="paired" && item.Adapter!=null && item.BuildId == Pins.Str("buildId") && item.Version == Pins.Str("version")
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
    public static async Task<JsonObject> Run(OpenWt ctx, string op, string? packages = null, string? token = null)
    {
        Require(op is "status" or "preflight" or "install" or "preview-rollback" or "rollback" or "recover", "无效的配套操作");
        if (op == "recover") Require(Recovery(ctx), "未发现属于本程序的火控事务");
        ctx.Available(op == "recover");
        if(ExistingPair.Present(ctx))
        {
            Require(op=="status",ExistingPair.Message);
            return ExistingPair.Validate(ctx);
        }
        if(op=="recover") Require(!Parse<JsonObject>(TextFile(ctx.At("work/release-263.lock"),8192)).Str("version").StartsWith("2.",StringComparison.Ordinal),ExistingPair.Message);
        var verified=op=="recover"?await Fixes.RecoveryOverlay(ctx):await Fixes.VerifiedOverlay(ctx);
        using var temp = new PrivateStage();
        var files = new List<FileStream>();
        try
        {
            foreach (var name in new[] { "pair.py", "layout.py", "bridge.py", "pins.json" })
            {
                var dst = temp.PathFor(name);
                using var source = typeof(PairBridge).Assembly.GetManifestResourceStream("pair." + name) ?? throw new IOException("缺少内嵌配套工具 " + name);
                var f = new FileStream(dst, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                files.Add(f); Fixes.StageHelper(name,source,f,verified); f.Flush(true);
            }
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
            using var process = Process.Start(start) ?? throw new IOException("配套工具无法启动");
            var errors = process.StandardError.ReadToEndAsync();
            var output = await process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync();
            var error = await errors;
            Require(output.Length > 0, "配套工具未返回结果 " + error[..Math.Min(error.Length, 360)]);
            var result = Parse<JsonObject>(output);
            if (op != "status") Require(process.ExitCode == 0 && result.Flag("ok"), result.Str("error") + " " + result.Str("message"));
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
