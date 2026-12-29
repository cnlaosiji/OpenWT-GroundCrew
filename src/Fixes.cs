// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// This release uses the reviewed standalone client. No executable path, URL,
// signing key or commit token is accepted from the WebView or catalog.
sealed class Fixes : IDisposable
{
    public const string Version = "0.1.1";
    const string ExeDigest = "bcd38271b6259b2c0ee1f12a10259d64c6511ddfc7eb8e9b2f0c55a78600af8a";
    const string PackageDigest = "3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3";
    public static bool Supported(OpenWt ctx) => ctx.Manifest.Str("buildId") == Standalone.Target && ctx.Manifest.Str("openwtVersion") == "1.0.2";
    public sealed class Refusal(string code, string text) : IOException(text) { public string Code { get; } = code; }
    // Created and released on the WPF dispatcher thread. No lock during commit or recovery.
    public sealed class LaunchLease : IDisposable
    {
        readonly Mutex mutex = new(false, @"Local\OpenWT.GroundCrew.Fixes.v1");
        bool owner;
        public LaunchLease()
        {
            try { owner = mutex.WaitOne(0); } catch (AbandonedMutexException) { owner = true; }
            if (!owner) { mutex.Dispose(); throw new IOException("补丁正在写入，请稍后启动"); }
        }
        public void Dispose() { if (owner) { owner = false; mutex.ReleaseMutex(); mutex.Dispose(); } }
    }
    static async Task<JsonObject> Invoke(OpenWt ctx, string op, string? folder = null, string? token = null)
    {
        Require(Supported(ctx), "仅适用 OpenWT 1.0.2 指定构建");
        using var stage = new PrivateStage();
        var path = stage.PathFor("OpenWTFixes.exe");
        using (var input = typeof(Fixes).Assembly.GetManifestResourceStream("groundcrew.fixes.exe") ?? throw new IOException("缺少内置补丁工具"))
        using (var dest = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) input.CopyTo(dest);
        using var held = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(Convert.ToHexStringLower(SHA256.HashData(held)) == ExeDigest, "内置补丁工具校验失败");
        var psi = new ProcessStartInfo(path)
        {
            WorkingDirectory = stage.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            RedirectStandardError = true
        };
        foreach (var key in psi.Environment.Keys.ToArray())
            if (key.StartsWith("DOTNET_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("CORECLR_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("COMPlus_", StringComparison.OrdinalIgnoreCase)) psi.Environment.Remove(key);
        psi.Environment["PATH"] = Environment.SystemDirectory;
        void Add(params string[] args) { foreach (var arg in args) psi.ArgumentList.Add(arg); }
        Add(op);
        if (op != "check") Add("--root", ctx.Root);
        if (op is "check" or "preview-install" or "install")
            Require(folder != null && Path.IsPathFullyQualified(folder), "请先检查补丁附件");
        if (folder != null) Add("--local", folder);
        if (token != null) Add("--token", token);
        if (op is "install" or "uninstall" or "recover") Add("--yes");
        using var process = Process.Start(psi) ?? throw new IOException("无法运行内置补丁工具");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(180));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { throw new IOException("补丁工具超时，请等待结束后重新检查"); }
        var line = (await output).TrimEnd('\r', '\n');
        Require(line.Length is > 0 and <= 65536 && !line.Contains('\n') && !line.Contains('\r') && (await error).Length == 0, "补丁工具返回异常");
        var r = JsonNode.Parse(line, null, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 5 })!.AsObject();
        if (process.ExitCode != 0 || !r.Flag("ok"))
        {
            if (process.ExitCode == 1 && r["ok"]?.GetValue<bool>() == false && r["launchAllowed"]?.GetValue<bool>() == false && r.Str("message") != "")
                throw new Refusal(r.Str("error"), r.Str("message"));
            throw new IOException("补丁工具执行失败");
        }
        var version = r.Str("version");
        Require(r.Str("id") == Station.CumulativeId && FixesTransport.ValidVersion(version), "补丁版本不匹配");
        if (op != "check")
        {
            Require(r.Flag("launchAllowed") && r["installed"]?.GetValue<bool>() is bool installed &&
                r["canRollback"]?.GetValue<bool>() == installed, "补丁状态异常，已停止");
            string actual = r["installedVersion"]?.GetValue<string>() ?? throw new InvalidDataException("缺少已安装版本");
            Require(r.Flag("installed") ? FixesTransport.ValidVersion(actual) : actual == "", "补丁安装记录异常");
            if (op is not ("preview-install" or "install"))
                Require(version == (actual == "" ? Version : actual), "补丁状态版本不一致");
        }
        if (op is "check" or "preview-install" or "install")
        {
            Require(r.Flag("verified") && r.Str("buildId") == Standalone.Target && Sha(r.Str("sha256")) &&
                (version != Version || r.Str("sha256") == PackageDigest) && r.Str("notes").Length > 0, "补丁附件不匹配");
        }
        return r;
    }
    bool? installed;
    bool recovery, verified, retry, offline, fallback, builtin;
    string? local;
    bool cached, transferFailed;
    string checkedAt = "";
    string reason = "", notes = "", source = "", route = "GitHub 直连", installedVersion = "", candidateVersion = "", candidateHash = "";
    FixesTransport.Lease? lease;
    readonly List<FileStream> pins = new();
    internal Func<FixesTransport.Release, Task<FixesTransport.Lease>>? Fetch;
    internal bool Retryable => retry;
    internal string TransferRoute = "";
    internal Action<string>? Stage;
    internal CancellationToken Stop;
    const string BuiltinNotes = "批量购买已研发配件时，银狮不够补满弹药也能先买配件。\n普通陆战按房间最高 BR 筛选地图，历史模式同时调整选图权重。";
    bool Newer => verified && installed == true && FixesTransport.Compare(candidateVersion, installedVersion) > 0;
    public object? View(OpenWt ctx) => !Supported(ctx) ? null : new
    {
        version = Version,
        builtinVersion = Version,
        installedVersion,
        candidateVersion,
        upgrade = Newer,
        installed,
        recovery,
        verified,
        retry,
        transferFailed,
        reason,
        source,
        cached,
        checkedAt,
        notes,
        route,
        offline,
        fallback,
        builtin
    };
    void Invalidate()
    {
        foreach (var pin in pins) pin.Dispose();
        pins.Clear(); lease?.Dispose(); lease = null; local = null; verified = retry = offline = fallback = builtin = false;
        transferFailed = cached = false; checkedAt = candidateHash = candidateVersion = notes = source = ""; route = "GitHub 直连";
    }
    public void Dispose() => Invalidate();
    public async Task<bool> Refresh(OpenWt ctx, bool launch = false)
    {
        installed = null; reason = ""; recovery = false; installedVersion = "";
        try
        {
            var report = await Invoke(ctx, launch ? "prelaunch" : "status");
            installed = report.Flag("installed"); installedVersion = report.Str("installedVersion");
            if (verified && installed == true && !Newer) Invalidate();
            return true;
        }
        catch (Exception ex)
        {
            Invalidate(); recovery = ex is Refusal { Code: "recovery_required" }; reason = ex.Message;
            if (launch) throw;
            return false;
        }
    }
    async Task Verify(OpenWt ctx, string folder, string? advertised)
    {
        Stop.ThrowIfCancellationRequested();
        foreach (var name in new[] { "fixes-catalog.json", "fixes-catalog.json.sig", Station.CumulativeId + ".zip" })
        {
            var input = File.Open(Inside(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read);
            pins.Add(input); FixesTransport.Limit(name, input.Length);
        }
        Stage?.Invoke(fallback ? "加速失败，已切回直连 · 正在验签" : builtin ? "正在核对内置补丁" : "正在验证补丁签名");
        var result = await Invoke(ctx, "check", folder);
        Stop.ThrowIfCancellationRequested();
        var version = result.Str("version");
        Require(advertised == null || version == advertised, "签名版本与发行标签不符");
        Require(result.Str("sha256") == Hash(Inside(folder, Station.CumulativeId + ".zip")), "补丁包摘要不一致");
        if (version == Version) FixesTransport.MatchBuiltin(folder);
        if (installed == true && FixesTransport.Compare(version, installedVersion) <= 0)
        {
            bool same = version == installedVersion;
            Invalidate();
            source = same ? "该版本已安装" : "已安装更高版本，保留当前补丁";
            return;
        }
        candidateHash = result.Str("sha256"); candidateVersion = version;
        local = folder; verified = true;
        notes = version == Version ? BuiltinNotes : result.Str("notes");
        source = builtin ? "内置补丁已验签" : offline ? "离线附件已验签" : fallback ? "已切回直连并验签" : "在线附件已验签";
    }
    public Task Check(OpenWt ctx, string? folder) => Check(ctx, folder, false);
    public async Task Check(OpenWt ctx, string? folder, bool force)
    {
        using var prior = folder == null && verified && !offline ? lease : null;
        var priorRoute = route;
        if (prior != null) lease = null;
        bool downloading = false;
        Invalidate(); ctx.Available();
        if (!await Refresh(ctx)) return;
        bool fromDisk = folder != null;
        try
        {
            if (folder != null)
            {
                offline = true; route = "本地附件";
                lease = new FixesTransport.Lease(DropPlan.CopyFolder(folder), false, false, Stop);
                await Verify(ctx, lease.Folder, null);
                return;
            }
            Stage?.Invoke("正在检查 GitHub 正式补丁");
            var answer = await FixesTransport.LatestAsync(force, Stop);
            var latest = answer?.Release;
            if (answer != null) { cached = answer.Cached; checkedAt = DateTimeOffset.FromUnixTimeSeconds(answer.CheckedUtc).ToLocalTime().ToString("HH:mm"); }
            Stop.ThrowIfCancellationRequested();
            if (latest == null) { source = "暂未找到匹配的正式补丁"; return; }
            if (installed == true && FixesTransport.Compare(latest.Version, installedVersion) <= 0)
            {
                source = latest.Version == installedVersion ? "已安装最新补丁" : "已安装更高版本，保留当前补丁";
                return;
            }
            if (latest.Version == Version)
            {
                source = "内置补丁已是最新版本";
                return;
            }
            TransferRoute = "";
            if (prior != null && latest.Files[2].Hash == Hash(Inside(prior.Folder, latest.Files[2].Name)))
            {
                var bytes = CrewRelease.Bounded(Inside(prior.Folder, latest.Files[2].Name), latest.Files[2].Length);
                Require(bytes.Length == latest.Files[2].Length, "补丁 ZIP 大小与清单不一致。");
                lease = new FixesTransport.Lease([latest.Catalog!, latest.Signature!, bytes], prior.ViaProxy, prior.Fallback, Stop);
                TransferRoute = priorRoute;
            }
            else
            {
                downloading = true;
                lease = Fetch != null ? await Fetch(latest) : await FixesTransport.FetchAsync(latest, null, null, Stop);
                downloading = false;
            }
            fallback = lease.Fallback;
            route = lease.ViaProxy ? (TransferRoute.Length > 0 ? TransferRoute : "加速线路") : "GitHub 直连";
            await Verify(ctx, lease.Folder, latest.Version);
        }
        catch (OperationCanceledException) { Invalidate(); throw; }
        catch (Exception ex)
        {
            Invalidate(); offline = fromDisk; transferFailed = downloading;
            source = ex is IOException or InvalidDataException ? ex.Message : "检查失败，稍后重试";
            retry = true; throw;
        }
    }
    public async Task<string> Import(OpenWt ctx, byte[][]? parts, Func<string, string, string[], Task<int>> ask, Action<string> progress, CancellationToken token)
    {
        Invalidate();
        ctx.Available();
        Require(Supported(ctx), "综合补丁仅适用于指定的 OpenWT 1.0.2 构建。");
        if (!await Refresh(ctx)) throw new IOException(reason);
        token.ThrowIfCancellationRequested();
        try
        {
            Stop = token;
            offline = true; route = "本地附件";
            progress("核对补丁签名和本地版本");
            lease = parts == null ? FixesTransport.Builtin(token) : new FixesTransport.Lease(parts, false, false, token);
            await Verify(ctx, lease.Folder, parts == null ? Version : null);
            if (!verified) return source;
            return await Change(ctx, "install", ask, progress);
        }
        finally { Invalidate(); Stop = default; }
    }
    public async Task<string> InstallBuiltin(OpenWt ctx, Func<string, string, string[], Task<int>> ask, Action<string> progress)
    {
        Invalidate(); ctx.Available(); progress("读取内置补丁");
        if (!await Refresh(ctx)) throw new IOException(reason);
        if (installed == true) return installedVersion == Version ? "已安装内置版本" : "已安装更高版本，保留当前补丁";
        try
        {
            builtin = true; offline = true; route = "内置补丁";
            lease = FixesTransport.Builtin(Stop);
            await Verify(ctx, lease.Folder, Version);
            return await Change(ctx, "install", ask, progress);
        }
        finally { Invalidate(); }
    }
    public async Task<string> Change(OpenWt ctx, string op, Func<string, string, string[], Task<int>> ask, Action<string> progress)
    {
        Require(op is "install" or "uninstall" or "recover", "无效的补丁操作");
        if (op != "install") Invalidate();
        if (op == "recover")
        {
            Require(!await Refresh(ctx) && recovery, "没有可恢复的补丁事务");
            if (await ask("恢复中断的版本补丁", ctx.Root + "\n恢复到操作前的状态。", ["确认恢复"]) != 0) return "已取消";
            Require(!await Refresh(ctx) && recovery, "事务状态已变化，请重新检查");
            progress("恢复版本补丁");
            try { await Invoke(ctx, op); } finally { await Refresh(ctx); }
            await Refresh(ctx, true);
            return "已恢复并通过启动检查";
        }
        bool install = op == "install";
        ctx.Available();
        if (!await Refresh(ctx)) throw new IOException(reason);
        if (!install && installed == false) return "尚未安装";
        Require(!install || verified && local != null && (installed == false || Newer), "请重新检查补丁版本");
        var folder = install ? local : null;
        var original = installedVersion;
        var target = install ? candidateVersion : "";
        var verb = !install ? "回退" : installed == true ? "升级" : "安装";
        progress("正在预检版本补丁");
        try
        {
            var preview = await Invoke(ctx, "preview-" + op, folder);
            var token = preview.Str("token");
            Require(preview.Str("installedVersion") == original, "安装状态已变化，请重新预览");
            if (install) Require(preview.Str("version") == target && preview.Str("sha256") == candidateHash, "预览与验签结果不一致");
            Require(Sha(token) && preview["changes"]?.GetValue<bool>() != null, "补丁预览无效");
            if (!preview.Flag("changes")) { Invalidate(); await Refresh(ctx); return install ? "已经安装" : "尚未安装"; }
            var versionText = install ? (original == "" ? "v" + target : "v" + original + " → v" + target) : "v" + original;
            var body = ctx.Root + "\nOpenWT 1.0.2 · " + Standalone.Target + "\n\n" +
                (install ? notes : "恢复到未安装综合补丁的原版。") +
                "\n\n" + (install ? "备份并更新" : "从备份恢复") + " backend/maps.py、core/reactive_gui.py";
            Stop.ThrowIfCancellationRequested();
            if (await ask(verb + "游戏版本补丁 " + versionText, body, ["确认" + verb]) != 0)
            {
                if (builtin) Invalidate();
                return "已取消";
            }
            Stop.ThrowIfCancellationRequested();
            ctx.Available(); progress("正在" + verb + "并复核版本补丁");
            var done = await Invoke(ctx, op, folder, token);
            Require(!install || done.Str("version") == target && done.Str("sha256") == candidateHash, "提交结果与预览不一致");
            Invalidate();
            Require(await Refresh(ctx) && installedVersion == target && done.Str("installedVersion") == target, "未确认补丁状态，请重新检查");
            await Refresh(ctx, true);
            Require(installedVersion == target, "启动检查时补丁状态已变化");
            return "版本补丁已" + verb;
        }
        catch (OperationCanceledException) { Invalidate(); throw; }
        catch { var disk = offline; Invalidate(); await Refresh(ctx); retry = install; offline = disk; throw; }
    }
}
