// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// This release uses the reviewed standalone client. No executable path, URL,
// signing key or commit token is accepted from the WebView or catalog.
sealed class Fixes : IDisposable
{
    public const string Version = "0.1.1";
    const string ExeDigest = "de32da37a9d3c58a38e2edf9305b9d7b9833961ef522f039addc52b7448eb4a1";
    const string PackageDigest = "3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3";
    public static bool Supported(OpenWt ctx) => ctx.Manifest.Str("buildId") == Standalone.Target && ctx.Manifest.Str("openwtVersion") == "1.0.2";
    public sealed class Refusal(string code, string text, string? detail=null) : IOException(detail ?? text)
    {
        public string Code { get; } = code;
        public string ToolMessage { get; } = text;
        public string? BaselineDetail { get; } = detail;
    }
    string? baselineIssue;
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
    // Only read probes can retry. Every success must come from the pinned CLI.
    static Task<JsonObject> Invoke(OpenWt ctx, string op, string? folder = null, string? token = null)
    {
        if (op is not ("status" or "prelaunch") || folder != null || token != null)
            return InvokeOnce(ctx,op,folder,token);
        return Task.Run(async () =>
        {
            for (var attempt=0;;attempt++)
            {
                try { return await InvokeOnce(ctx,op,null,null); }
                catch (Refusal failure) when (failure.Code is "wrong_build" or "unsafe_path" or "PermissionError" or "FileNotFoundError"
                    or "NotADirectoryError" or "IsADirectoryError" or "baseline"
                    || failure.Code.StartsWith("baseline:",StringComparison.Ordinal))
                {
                    (string Message,bool Retryable) result;
                    try { result=PatchBaseline.Inspect(ctx.Root,failure.Code); }
                    catch (Exception e) when (e is not OutOfMemoryException) { result=("",false); }
                    if (result.Retryable && attempt<2)
                    {
                        await Task.Delay(attempt==0 ? 250 : 600);
                        continue;
                    }
                    if (string.IsNullOrWhiteSpace(result.Message)) throw;
                    throw new Refusal(failure.Code,failure.ToolMessage,result.Message);
                }
            }
        });
    }
    static async Task<JsonObject> InvokeOnce(OpenWt ctx, string op, string? folder, string? token)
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
            {
                if (r.Str("error") == "update_tool") throw new FixesTransport.LauncherRequired("请点击「地勤站更新」，升级后再检查补丁。");
                throw new Refusal(r.Str("error"), r.Str("message"));
            }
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
            var schema = r["installedSchema"]?.GetValue<int>() ?? -1;
            var files = Paths(r, "installedTargets");
            if (actual == "") Require(schema == 0 && files.Length == 0, "未安装状态异常。");
            else
            {
                FixesTransport.ValidateTargets(files, schema);
                Require(schema == 1 || FixesTransport.Compare(actual, "0.1.3") >= 0, "已装补丁格式与版本不一致。");
            }
            if (op is "status" or "prelaunch") Require(FixesTransport.IsBridge(Digest(ctx.At("core/session_composer.py"))) == files.Contains("core/session_composer.py"), "会话桥接与补丁记录不一致，请核对游戏版本补丁。");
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
    // This is a read-only snapshot for the built-in helpers. No user or package
    // can supply an exception to their original pins. A fresh tool verdict and
    // the same physical bytes on both sides of it are required.
    internal static async Task<Dictionary<string, string>> VerifiedOverlay(OpenWt ctx, bool all = false)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Supported(ctx)) return result;
        const string composer = "core/session_composer.py", mode = "core/mode_gui.py";
        var current = Digest(ctx.At(composer));
        bool linked = FixesTransport.IsBridge(current);
        if (!File.Exists(ctx.At("work/" + Station.CumulativeId + "/installed.json")))
        {
            Require(!linked, "检测到未核实的会话桥接，请检查游戏版本补丁。");
            return result;
        }
        // Only the standalone ZIP comparison needs all targets. Ordinary
        // operations use a single fresh tool verdict, never a cached one.
        var names = all ? FixesTransport.ApprovedNames : new[] { composer, mode };
        var before = names.ToDictionary(n => n, n => Digest(ctx.At(n)), StringComparer.Ordinal);
        var confirm = await Invoke(ctx, "prelaunch");
        var files = Paths(confirm, "installedTargets");
        Require(confirm.Flag("installed") && linked == files.Contains(composer) && Digest(ctx.At(composer)) == current, "补丁与本机会话文件不一致，请刷新。");
        foreach (var file in files)
        {
            if (!before.TryGetValue(file, out string? digest)) continue;
            Require(Sha(digest) && Hash(ctx.At(file)) == digest, "补丁状态已变化，请重新检查。");
            result[file] = digest!;
        }
        if (!all && result.ContainsKey(mode)) result["catalog"] = InstalledCatalog(ctx, confirm.Str("installedVersion"));
        return result;
    }

    // A pending fire-control transaction owns release-263.lock. The regular
    // status command must refuse it. Authenticate the stored bundle with the
    // same pinned --local check before trusting an exception to the stock pin.
    internal static async Task<Dictionary<string, string>> RecoveryOverlay(OpenWt ctx)
    {
        var marker = JsonNode.Parse(CrewRelease.Bounded(ctx.At("work/release-263.lock"), 8192), null,
            new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 })!.AsObject();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!marker.ContainsKey("modeProof")) return result; // legacy transactions require stock
        var proof = marker["modeProof"]!.AsObject();
        string key = proof.Str("catalog"), physical = proof.Str("hash");
        const string mode = "core/mode_gui.py";
        Require(Supported(ctx) && Sha(key) && Sha(physical) && Hash(ctx.At(mode)) == physical, "界面组件已变化，保留恢复现场。");
        var raw = CrewRelease.Bounded(ctx.At("work/" + Station.CumulativeId + "/" + key + ".bundle"), 2 << 20);
        var parts = JsonSerializer.Deserialize<byte[][]>(raw);
        Require(parts is [not null, not null, not null] && JsonSerializer.SerializeToUtf8Bytes(parts).AsSpan().SequenceEqual(raw), "补丁备份格式无效。");
        using var local = new FixesTransport.Lease(parts!, false, false, default);
        var release = FixesTransport.LocalRelease(local.Folder);
        Require(release.Schema == 2 && release.Files[0].Hash == key && release.ModeHash == physical &&
            InstalledCatalog(ctx, release.Version) == key, "无法核实中断时的补丁版本，保留恢复现场。");
        Match(await Invoke(ctx, "check", local.Folder), release);
        result[mode] = physical; result["catalog"] = key;
        return result;
    }

    internal static void StageHelper(string name, Stream source, FileStream destination, Dictionary<string, string> verified)
    {
        if (name != "pair.py") { source.CopyTo(destination); return; }
        using var sr = new StreamReader(source, Encoding.UTF8);
        var body = sr.ReadToEnd();
        string mode = verified.GetValueOrDefault("core/mode_gui.py") ?? "";
        string catalog = verified.GetValueOrDefault("catalog") ?? "";
        Require(mode == "" && catalog == "" || Sha(mode) && Sha(catalog), "界面组件校验异常。");
        destination.Write(Encoding.UTF8.GetBytes(body.Replace("@VERIFIED_MODE_GUI@", mode, StringComparison.Ordinal).Replace("@VERIFIED_MODE_CATALOG@", catalog, StringComparison.Ordinal)));
    }
    static string[] Paths(JsonObject row, string field)
    {
        if (row[field] is not JsonArray values) throw new InvalidDataException("未返回补丁文件列表。");
        return values.Select(p => p?.GetValue<string>() ?? "").ToArray();
    }
    static void Match(JsonObject row, FixesTransport.Release release)
    {
        Require(row.Str("version") == release.Version && row["schema"]?.GetValue<int>() == release.Schema &&
            row.Str("catalogSha256") == release.Files[0].Hash && row.Str("sha256") == release.Files[2].Hash &&
            row["minLauncherVersion"]?.GetValue<string>() == release.Minimum && row.Str("notes") == release.Notes &&
            Paths(row, "targets").SequenceEqual(release.Targets), "补丁工具结果与签名清单不一致。");
    }
    // Only used after the embedded client verified the receipt and installed files.
    // This extra check can reject a changed identity but cannot authorize a write.
    static string InstalledCatalog(OpenWt ctx, string version)
    {
        if (version == "") return "";
        if (version == Version) return FixesTransport.BaselineCatalog;
        var bytes = CrewRelease.Bounded(ctx.At("work/" + Station.CumulativeId + "/installed.json"), 8192);
        var receipt = JsonNode.Parse(bytes, null, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 4 })!;
        Require(receipt.Str("owner") == Station.CumulativeId && receipt.Str("version") == version && Sha(receipt.Str("catalog")), "补丁记录已变化，请刷新。");
        return receipt.Str("catalog");
    }
    internal long BuiltinSuccess { get; private set; }
    internal string Suggestion { get; set; } = "";
    internal bool OnBuiltin => installed==true && installedVersion==Version && !recovery && reason.Length==0;
    internal string? Suggest(FixesTransport.Latest? answer)
    {
        if (!OnBuiltin || answer == null || answer.Cached || !IsNewCandidate(answer.Release)) return null;
        return answer.Release.Version;
    }
    bool IsNewCandidate(FixesTransport.Release release)
    {
        if (installed != true) return true;
        Require(release.Schema >= installedSchema, "已安装新版格式的补丁，不能切回旧格式。");
        int order = FixesTransport.Compare(release.Version, installedVersion);
        Require(order >= 0, "已安装更高版本，不能覆盖为旧版。");
        if (order > 0) return true;
        Require(release.Schema == installedSchema && release.Files[0].Hash == installedCatalog && release.Targets.SequenceEqual(installedTargets), "同版本补丁内容冲突，已保留现有版本。");
        return false;
    }
    static string TargetSummary(string[] oldFiles, string[] nextFiles, JsonObject preview)
    {
        string[] Sort(IEnumerable<string> values) => values.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var affected = Sort(oldFiles.Union(nextFiles, StringComparer.Ordinal));
        var added = Sort(nextFiles.Except(oldFiles, StringComparer.Ordinal));
        var removed = Sort(oldFiles.Except(nextFiles, StringComparer.Ordinal));
        Require(Paths(preview, "affectedTargets").SequenceEqual(affected) && Paths(preview, "removedTargets").SequenceEqual(removed) &&
            Paths(preview, "addedTargets").SequenceEqual(added), "本次预览涉及的文件已变化。");
        var rows = new List<string>();
        if (nextFiles.Length > 0) rows.Add("备份并更新 " + nextFiles.Length + " 个文件\n" + string.Join("\n", nextFiles));
        if (removed.Length > 0) rows.Add("恢复原件 " + removed.Length + " 个\n" + string.Join("\n", removed));
        return string.Join("\n\n", rows);
    }
    // Optional presentation data only. The catalog and the embedded client authorize changes.
    static FixesTransport.Release WithDetails(FixesTransport.Release release, byte[] bytes)
    {
        Require(bytes.Length == release.Files[2].Length && Convert.ToHexStringLower(SHA256.HashData(bytes)) == release.Files[2].Hash,
            "读取修复明细时补丁内容已变。");
        release = release with { Details = release.Includes.Select((key,i) => new[] { key, i == 0 ? release.Notes : "" }).ToArray() };
        using var zip = new ZipArchive(new MemoryStream(bytes, false));
        var member = zip.GetEntry("fixes.json");
        if (member == null || member.Length is <= 0 or >= 524288) return release;
        try
        {
            using var stream = member.Open();
            var raw = new byte[member.Length];
            stream.ReadExactly(raw);
            using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 16 });
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return release;
            var index = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var item in items.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var id) || id.GetString() is not string key || !release.Includes.Contains(key)) continue;
                string Text(string k) => item.TryGetProperty(k, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
                var title = Text("title");
                var scope = Text("scope");
                if (title.Length is > 0 and <= 256 && scope.Length <= 4096) index.TryAdd(key, [title, scope]);
            }
            return release with { Details = release.Includes.Select(id => index.GetValueOrDefault(id) ?? new[] { id, "" }).ToArray() };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return release; }
    }

    static FixesTransport.Release ReadInstalled(OpenWt ctx, string catalog, int schema, string actual, string[] files)
    {
        var path = ctx.At("work/" + Station.CumulativeId + "/" + catalog + ".bundle");
        var parts = JsonSerializer.Deserialize<byte[][]>(CrewRelease.Bounded(path, 2 << 20));
        Require(parts is [not null, not null, not null], "补丁备份格式无效。");
        var release = FixesTransport.Signed(JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, catalog = parts![0], signature = Encoding.ASCII.GetString(parts[1]) }), schema);
        Require(release.Version == actual && release.Targets.SequenceEqual(files) && release.Files[0].Hash == catalog &&
            release.Files[2].Length == parts[2].Length && Convert.ToHexStringLower(SHA256.HashData(parts[2])) == release.Files[2].Hash, "已安装补丁与签名记录不符。");
        return WithDetails(release, parts[2]);
    }
    internal async Task RequireTrialBase(OpenWt ctx, bool recovering = false)
    {
        const string sha="b1137ea69c56b0a4a02864e6ad092233c9c29fa30e051b04c1de1cc90ee30f32";
        const string message="请先在「游戏版本补丁」安装综合补丁 0.1.8。";
        Require(Supported(ctx),message);
        if (!recovering)
        {
            await Refresh(ctx,true);
            Require(installed==true && installedRelease?.Version=="0.1.8" && installedCatalog==sha,message);
            return;
        }
        Require(InstalledCatalog(ctx,"0.1.8")==sha,message);
        var bytes=CrewRelease.Bounded(ctx.At("work/"+Station.CumulativeId+"/"+sha+".bundle"),2<<20);
        var parts=JsonSerializer.Deserialize<byte[][]>(bytes);
        Require(parts is [not null,not null,not null],"补丁备份不完整。");
        using var bundle=new FixesTransport.Lease(parts!,false,false,default);
        var release=FixesTransport.LocalRelease(bundle.Folder);
        Require(release.Version=="0.1.8" && release.Files[0].Hash==sha,message);
        Match(await Invoke(ctx,"check",bundle.Folder),release);
    }
    internal void VerifyHistoricalState(string version)
    {
        if(version is "2.1.2" or "2.1.3" or LocalR5.Version){
            Require(installed==true && installedRelease!=null &&
                (installedRelease.Version=="0.1.8" && installedCatalog=="b1137ea69c56b0a4a02864e6ad092233c9c29fa30e051b04c1de1cc90ee30f32" ||
                 version=="2.1.2" && installedRelease.Version=="0.1.7" && installedCatalog=="99865133c443726f8c9a1f9b185852feb784efecda292f25c8d8382d231f7a23"),
                "现有陆战 AI 与综合补丁不匹配，请用原配套启动器检查。");
            return;
        }
        Require(installed==false || installedRelease!=null &&
            (installedRelease.Version=="0.1.6" && installedCatalog=="4edd183199f9afd606bcd678428397fa049249e800fb8c91c5f6b9792404df1d" ||
             installedRelease.Version=="0.1.7" && installedCatalog=="99865133c443726f8c9a1f9b185852feb784efecda292f25c8d8382d231f7a23" ||
             version=="2.1.1" && installedRelease.Version=="0.1.8" && installedCatalog=="b1137ea69c56b0a4a02864e6ad092233c9c29fa30e051b04c1de1cc90ee30f32"),
            "现有陆战 AI 与综合补丁不匹配，请用原配套启动器检查。");
    }
    FixesTransport.Release? installedRelease;
    bool? installed;
    int installedSchema;
    string[] installedTargets = [];
    string installedCatalog = "";
    FixesTransport.Release? candidate;
    bool needsLauncher;
    bool recovery, verified, retry, offline, fallback, builtin;
    string? local;
    bool cached, transferFailed;
    string checkedAt = "";
    string reason = "", notes = "", source = "", route = "GitHub 直连", installedVersion = "", candidateVersion = "";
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
        suggested = OnBuiltin ? Suggestion : "",
        installedSchema,
        installedTargets,
        installedNotes = installedRelease?.Notes ?? "",
        installedDetails = installedRelease?.Details,
        candidateDetails = candidate?.Details,
        installedCount = installedRelease?.Includes.Length ?? 0,
        candidateVersion,
        candidateSchema = candidate?.Schema ?? 0,
        targetCount = candidate?.Targets.Length ?? 0,
        fixCount = candidate?.Includes.Length ?? 0,
        needsLauncher,
        upgrade = Newer,
        installed,
        recovery,
        verified,
        retry,
        transferFailed,
        reason,
        baselineIssue,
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
        pins.Clear(); candidate = null; needsLauncher = false; lease?.Dispose(); lease = null; local = null; verified = retry = offline = fallback = builtin = false;
        transferFailed = cached = false; checkedAt = candidateVersion = notes = source = ""; route = "GitHub 直连";
    }
    public void Dispose() => Invalidate();
    public async Task<bool> Refresh(OpenWt ctx, bool launch = false)
    {
        installedRelease = null; installed = null; reason = ""; baselineIssue=null; recovery = false; installedVersion = ""; installedSchema = 0; installedTargets = []; installedCatalog = "";
        try
        {
            var report = await Invoke(ctx, launch ? "prelaunch" : "status");
            installed = report.Flag("installed"); installedVersion = report.Str("installedVersion");
            installedSchema = report["installedSchema"]!.GetValue<int>(); installedTargets = Paths(report, "installedTargets");
            installedCatalog = InstalledCatalog(ctx, installedVersion);
            if (installedSchema == 2)
            {
                installedRelease = ReadInstalled(ctx, installedCatalog, installedSchema, installedVersion, installedTargets);
                if (installedTargets.Contains("core/session_composer.py"))
                    Require(FixesTransport.BridgeVersion(Digest(ctx.At("core/session_composer.py"))) ==
                        FixesTransport.ExpectedBridge(installedRelease), "桥接文件与已装版本不符。");
            }
            if (launch && ctx.Recent is { Stage:LaunchDiagnostics.Phase.Patch or LaunchDiagnostics.Phase.Pair } run)
                run.VerifiedPatch(installedVersion);
            if (verified && candidate != null && installed == true && (!Newer || candidate.Schema < installedSchema)) Invalidate();
            return true;
        }
        catch (Exception ex)
        {
            Invalidate(); installed = null; installedVersion = installedCatalog = ""; installedSchema = 0; installedTargets = []; needsLauncher = ex is FixesTransport.LauncherRequired; recovery = ex is Refusal { Code: "recovery_required" }; reason = ex.Message;
            if (ex is Refusal { BaselineDetail: not null } f) baselineIssue=f.ToolMessage;
            if (launch) throw;
            return false;
        }
    }
    async Task Verify(OpenWt ctx, string folder, string? advertised, FixesTransport.Release? expected = null)
    {
        Stop.ThrowIfCancellationRequested();
        foreach (var name in new[] { "fixes-catalog.json", "fixes-catalog.json.sig", Station.CumulativeId + ".zip" })
        {
            var input = File.Open(Inside(folder, name), FileMode.Open, FileAccess.Read, FileShare.Read);
            pins.Add(input); FixesTransport.Limit(name, input.Length);
        }
        Stage?.Invoke(fallback ? "加速失败，已切回直连 · 正在验签" : builtin ? "正在核对内置补丁" : "正在验证补丁签名");
        var release = FixesTransport.LocalRelease(folder);
        Require(expected == null || release.Schema == expected.Schema && release.Files.SequenceEqual(expected.Files), "下载的补丁与签名目录不符。");
        var result = await Invoke(ctx, "check", folder);
        Match(result, release);
        Stop.ThrowIfCancellationRequested();
        var version = result.Str("version");
        Require(advertised == null || version == advertised, "签名版本与发行标签不符");
        Require(result.Str("sha256") == Hash(Inside(folder, Station.CumulativeId + ".zip")), "补丁包摘要不一致");
        if (version == Version) FixesTransport.MatchBuiltin(folder);
        if (!IsNewCandidate(release)) { Invalidate(); source = "该版本已安装"; return; }
        candidate = release.Schema == 2 ? WithDetails(release, CrewRelease.Bounded(Inside(folder, Station.CumulativeId + ".zip"), 1 << 20)) : release;
        candidateVersion = version;
        local = folder; verified = true;
        notes = version == Version ? BuiltinNotes : result.Str("notes");
        source = builtin ? "内置补丁已验签" : offline ? "离线附件已验签" : fallback ? "已切回直连并验签" : "在线附件已验签";
    }
    public Task Check(OpenWt ctx, string? folder) => Check(ctx, folder, false);
    public async Task Check(OpenWt ctx, string? folder, bool force)
    {
        Suggestion="";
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
            if (!IsNewCandidate(latest)) { source = "已安装最新补丁"; return; }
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
            await Verify(ctx, lease.Folder, latest.Version, latest);
        }
        catch (OperationCanceledException) { Invalidate(); throw; }
        catch (Exception ex)
        {
            Invalidate(); needsLauncher = ex is FixesTransport.LauncherRequired; offline = fromDisk; transferFailed = downloading;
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
        catch (FixesTransport.LauncherRequired ex) { Invalidate(); needsLauncher = true; source = ex.Message; return ex.Message; }
        finally { if (!needsLauncher) Invalidate(); Stop = default; }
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
        Require(!install || candidate != null && verified && local != null && (installed == false || Newer), "请重新检查补丁版本");
        var folder = install ? local : null;
        var fromBuiltin = builtin;
        var original = installedVersion;
        int originalSchema = installedSchema;
        var before = installedTargets;
        var after = install ? candidate!.Targets : Array.Empty<string>();
        var afterCatalog = install ? candidate!.Files[0].Hash : "";
        var afterSchema = install ? candidate!.Schema : 0;
        Require(!TrialAi.Current(ctx),"请先在下载中心回退陆战 AI 测试版，再更改综合补丁。");
        ExistingPair.RequireMutable(ctx);
        var target = install ? candidateVersion : "";
        var verb = !install ? "回退" : installed == true ? "升级" : "安装";
        progress("正在预检版本补丁");
        try
        {
            ExistingPair.RequireMutable(ctx);
            var preview = await Invoke(ctx, "preview-" + op, folder);
            var token = preview.Str("token");
            Require(preview.Str("installedVersion") == original && preview["installedSchema"]!.GetValue<int>() == originalSchema && Paths(preview, "installedTargets").SequenceEqual(before) && InstalledCatalog(ctx, original) == installedCatalog, "安装状态已变化，请重新预览");
            if (install) Match(preview, candidate!);
            Require(Sha(token) && preview["changes"]?.GetValue<bool>() != null, "补丁预览无效");
            if (!preview.Flag("changes")) { Invalidate(); await Refresh(ctx); return install ? "已经安装" : "尚未安装"; }
            var summary = TargetSummary(before, after, preview);
            var versionText = install ? (original == "" ? "v" + target : "v" + original + " → v" + target) : "v" + original;
            var body = ctx.Root + "\nOpenWT 1.0.2 · " + Standalone.Target + "\n\n" +
                (install ? notes : "恢复到未安装综合补丁的原版。") +
                "\n\n" + summary;
            Stop.ThrowIfCancellationRequested();
            if (await ask(verb + "游戏版本补丁 " + versionText, body, ["确认" + verb]) != 0)
            {
                if (builtin) Invalidate();
                return "已取消";
            }
            Stop.ThrowIfCancellationRequested();
            ctx.Available(); progress("正在" + verb + "并复核版本补丁");
            ExistingPair.RequireMutable(ctx);
            var done = await Invoke(ctx, op, folder, token);
            if (install) Match(done, candidate!);
            Invalidate();
            Require(await Refresh(ctx) && installedVersion == target && done.Str("installedVersion") == target && installedSchema == afterSchema && installedCatalog == afterCatalog && installedTargets.SequenceEqual(after) && Paths(done, "installedTargets").SequenceEqual(after), "未确认补丁状态，请重新检查");
            await Refresh(ctx, true);
            Require(installedVersion == target && installedCatalog == afterCatalog && installedSchema == afterSchema && installedTargets.SequenceEqual(after), "启动检查时补丁状态已变化");
            Suggestion = "";
            if(install && fromBuiltin && target==Version && original=="") BuiltinSuccess++;
            return "版本补丁已" + verb;
        }
        catch (OperationCanceledException) { Invalidate(); throw; }
        catch { var disk = offline; Invalidate(); await Refresh(ctx); retry = install; offline = disk; throw; }
    }
}
