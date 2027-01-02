namespace Wop;

static class OwtJson
{
    public static string Str(this JsonNode? node, string key) => node?[key]?.ToString() ?? "";
    public static bool Flag(this JsonNode? node, string key) => node?[key]?.GetValue<bool>() == true;
    public static IEnumerable<JsonObject> Rows(this JsonNode? node, string key) => node?[key] is JsonArray arr ? arr.OfType<JsonObject>() : [];
}

sealed partial class OpenWt(Game game, string? testSettings = null)
{
    public const string ModTool = "backend/mod_manager.py", DeltaTool = "upgrade/delta.py";
    public static readonly string[] Required = ["OpenWT.exe", "manifests/client.json", "client/config.blk", "runtime/python/python.exe", ModTool, DeltaTool];
    public static bool Detect(string path) => !string.IsNullOrEmpty(path) && Required.All(f => File.Exists(Path.Combine(path, f)));
    public static string Diagnostic(string message)
    {
        if(message.Contains("missing_grp_model",StringComparison.Ordinal))
        {
            var names=Regex.Matches(message,@"→\s*([a-zA-Z0-9_./-]+)\s*\(missing_grp_model\)")
                .Select(m=>m.Groups[1].Value).Distinct().Take(4);
            return "缺少载具或武器模型，原生预检未通过。请核对游戏资源和模组依赖。\n"+string.Join("、",names)+"\n"+message;
        }
        var mismatch = Regex.Match(message, @"Unverified mode GUI source ([^\s]+)");
        if (!mismatch.Success) return message;
        return "OpenWT 未通过界面文件校验（" + Path.GetFileName(mismatch.Groups[1].Value)
            + "），自定义玩法可能无法加载。可先停用相关模组，或使用与本体匹配的发行文件。";
    }
    public string Root => game.Root;
    public string At(string f) => game.At(f);
    public OpenOptions Settings { get; private set; } = new(game, testSettings);
    public JsonObject Library { get; private set; } = new();
    public List<JsonObject> Queue { get; } = [];
    public string? LastCheck { get; set; }
    public string? LastUpdate { get; private set; }
    public string? Notice { get; private set; }
    public JsonObject Manifest { get; private set; } = ReadManifest(game);
    public Station Station { get; } = new();
    public CatalogCenter Center { get; } = new(game);
    public Fixes Fixes { get; } = new();
    public QuickSettings Quick {get;}=new();
    public HqService Hq { get; } = new();
    public bool Blocked => Hq.Pending(this) || PairBridge.Recovery(this) || Standalone.Pending(this) || Directory.Exists(At("work/update-txn")) || Directory.Exists(At("work/mod-runtime/pending-change"));
    public bool OfficialBusy => File.Exists(At("work/release-263.lock")) && !PairBridge.Recovery(this) || File.Exists(At("work/offline263-active.request"))
#if !CATALOG_TEST && !STATION_ISOLATED
        || new[] { "OpenWT", "启动器", "aces" }.Any(n => Process.GetProcessesByName(n).Any(p => { using (p) { if (n != "启动器") return true; try { return CI.Equals(p.MainModule?.FileName, At("启动器.exe")); } catch { return true; } } }))
        || System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x => x.Port == 46263)
#endif
        ;
    public void Available(bool recovery = false)
    {
        Require(!OfficialBusy, "游戏、原版启动器或更新正在运行，请先正常退出。");
        Require(recovery || !Blocked, "存在未完成的事务，请先恢复。");
    }
    static JsonObject ReadManifest(Game g)
    {
        var doc = JsonNode.Parse(TextFile(g.At("manifests/client.json")))!.AsObject();
        Require(doc.Str("launcherInterface") == "openwt-v3" && doc.Str("clientBuild") != "", "当前启动接口不兼容，需要 OpenWT v3。");
        return doc;
    }
    public Installation Info() => new(Root, Manifest.Str("openwtVersion"), Manifest.Str("clientBuild"), "OpenWT", "已识别", true, OfficialBusy, Blocked, false);
    public object Snapshot() => new
    {
        settings = Settings,
        hq = Hq.View(this),
        library = Library,
        queue = Queue,
        lastCheck = LastCheck,
        lastUpdate = LastUpdate,
        station = Station.View(this),
        center = Center.View(this),
        fixes = Fixes.View(this),
        pairRecovery = PairBridge.Recovery(this),
        aiCleanup = CleanupAvailable,
        standaloneRollback = Standalone.CanRestore(this),
        standalonePending = Standalone.Pending(this),
        builtInNames = Manifest.Str("buildId") == Standalone.Target,
        notice = Notice,
        profile = Manifest.Str("profileRoot"),
        buildId = Manifest.Str("buildId"),
        decals = File.Exists(At("OpenWT贴花管理器.exe"))
    };
    public VisitCache Visits { get; } = new();
    public async Task Refresh()
    {
        Notice = null;
        CleanupAvailable=false;
        if (OfficialBusy || Blocked) return;
        Manifest = ReadManifest(game); Settings = new OpenOptions(game, testSettings);
        try
        {
            var file = At("audit/update-result.json");
            if (File.Exists(file))
            {
                var last = JsonNode.Parse(TextFile(file));
                LastUpdate = (last.Flag("ok") ? "上次更新成功 · " : "上次更新未完成 · ") + last.Str("message") + last.Str("error");
            }
        }
        catch (Exception) { LastUpdate = "无法读取上次更新报告"; }
        try
        {
            var stamp=Visits.Generation;
            await ProbeCleanup();
            Library = await Tool(ModTool, ["library"]);
            if (ExistingPair.Present(this) && !TrialAi.Current(this)) Notice = ExistingPair.Message;
            if (Library.Str("summary").Contains("Unverified mode GUI source")) Notice = Diagnostic(Library.Str("summary"));
            foreach (var m in Library.Rows("mods"))
            {
                if (FirstTest.Protected(m.Str("id"))) m["firstTestLocked"] = true;
                m["tags"] = JsonSerializer.SerializeToNode(ModTags.Classify(null, m));
                if (m.Str("scope") == "normal" && !m.Flag("missing")) ReadCard(m);
            }
            if(Library.Flag("ok")) Visits.Library(stamp); else Visits.Dirty();
        }
        catch (Exception e) { Visits.Dirty(); Library = new(); Notice = e.Message; }
    }
    void ReadCard(JsonObject m)
    {
        try
        {
            var src = m.Str("source"); if (src == "" || src != Path.GetFileName(src)) return;
            var path = At("Mod/" + src); var folder = Directory.Exists(path);
            using var zip = folder ? null : ZipFile.OpenRead(path);
            var doc = JsonNode.Parse(folder ? TextFile(Inside(path, "mod.json")) : ReadEntry(zip!.GetEntry("mod.json")));
            if (doc.Str("id") != m.Str("id")) return;
            m["tags"] = JsonSerializer.SerializeToNode(ModTags.Classify(doc, m));
            m["author"] = doc.Str("author");
            if(Regex.IsMatch(m.Str("id"),@"^live_sight_[a-f0-9]{20}$") && doc?["assets"]?["sights"] is JsonArray sights)
            {
                var scopes=sights.Select(x=>x?.ToString().Split('/')).Where(a=>a?.Length==3 && a[0]=="UserSights")
                    .GroupBy(a=>a![1],CI).Select(a=>LocalScope(a.Key)+" × "+a.Count());
                m["sightScope"]=string.Join("、",scopes);
            }
            if (doc.Str("github") != "") m["repo"] = Feed.Repository(doc.Str("github"));
            if (folder)
            {
                var pic = Inside(path, "preview.png");
                if (File.Exists(pic) && new FileInfo(pic).Length <= 3145728) { using var read = File.OpenRead(pic); m["cover"] = Game.Image(read); }
            }
            else if (zip!.GetEntry("preview.png") is { Length: <= 3145728 } thumb)
            {
                using var read = thumb.Open(); m["cover"] = Game.Image(read);
            }
        }
        catch (Exception) {/* optional local metadata */}
    }
    public ProcessStartInfo Entry(bool check)
    {
        Available();
        var psi = new ProcessStartInfo(At("OpenWT.exe")) { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(check ? "--check-only" : "--direct");
        if (check)
        {
            if (Settings.Values["login"] == "yes") psi.ArgumentList.Add("--switch-account");
            if (Settings.Values["debug"] == "yes") psi.ArgumentList.Add("--debug");
        }
        return psi;
    }
    public LaunchDiagnostics? Recent { get; set; }
    internal LaunchDiagnostics Begin(LaunchDiagnostics.Mode action) =>
        Recent=new LaunchDiagnostics(Root,action){Recognized=Fixes.Supported(this)};
    public async Task<string> Preflight()
    {
        var run=Begin(LaunchDiagnostics.Mode.Manual);
        run.Stage=LaunchDiagnostics.Phase.Environment;
        try{
            using var p=Process.Start(Entry(true))??throw new IOException("无法调用 OpenWT 环境检查");
            await p.WaitForExitAsync();
            string failure=run.Complete(p.ExitCode);
            LastCheck=(p.ExitCode==0?"检查通过":"检查失败")+" · "+DateTime.Now.ToString("HH:mm:ss");
            if(p.ExitCode!=0)throw new LaunchProblem(failure);
            return "OpenWT 环境检查通过。";
        }
        catch(Exception ex) when(ex is not LaunchProblem and not OutOfMemoryException){throw new LaunchProblem(run.Failed(ex));}
    }
    public async Task<JsonObject> Tool(string tool, string[] args, bool plan = false)
    {
        Require(tool is ModTool or DeltaTool && args.Length > 0, "不支持的 OpenWT 工具");
        if (tool == ModTool) FirstTest.CheckNative(args);
        if (!(tool==ModTool && args is ["link"]) && args[0] is not ("library" or "sniff" or "preview" or "explain" or "status" or "export"))
        {
            if (TrialAi.Current(this) && tool==ModTool && args[0]!="install") TrialAi.VerifyCurrent(this);
            else ExistingPair.RequireMutable(this);
        }
        Available(args[0] == "recover");
        var psi = new ProcessStartInfo(At("runtime/python/python.exe"))
        {
            WorkingDirectory = Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { "-B", "-X", "utf8", At(tool) }.Concat(args))
        {
            Require(!string.IsNullOrWhiteSpace(arg) && arg.IndexOfAny(['\r', '\n', '\0']) < 0, "无效的操作参数");
            psi.ArgumentList.Add(arg);
        }
        if(tool==ModTool && args[0] is "sniff" or "preview" or "apply")
            Require(psi.FileName.Length+psi.ArgumentList.Sum(x=>x.Length+4)<32000,"这批路径太长，请缩短目录名或分批添加、安装。");
        using var p = Process.Start(psi) ?? throw new IOException("OpenWT 管理进程启动失败");
        var error = p.StandardError.ReadToEndAsync(); string json = await p.StandardOutput.ReadToEndAsync();
        await p.WaitForExitAsync(); var stderr = await error;
        if (json.Length == 0) throw new IOException("管理工具没有返回结果。\n" + stderr[..Math.Min(900, stderr.Length)]);
        var report = JsonNode.Parse(json)!.AsObject();
        if(tool==ModTool && args is ["link"] && (p.ExitCode!=0 || !report.Flag("ok")))
            throw new ModGateProblem("原生资源检查未通过，请检查模组依赖、模型和游戏版本。");
        if (plan && (report.Flag("needOfficial") || report.Flag("needEngine") || report.Rows("conflicts").Any(x => x.Str("winner") == ""))) return report;
        if (p.ExitCode != 0 || !report.Flag("ok")) throw new InvalidDataException(report.Str("error") + report.Str("message") + " " + string.Join("、", report.Rows("mods").Where(m => m.Str("error") != "").Select(m => m.Str("name") + " " + m.Str("error"))));
        return report;
    }
    public async Task Enqueue(string[] inputs,bool requireAll=false)
    {
        Require(inputs.Length is > 0 and <= 128, "每次请选择 1 到 128 个来源");
        var paths = inputs.Select(p => CI.Equals(Path.GetFileName(p), "mod.json") ? Path.GetDirectoryName(p)! : p).Distinct(CI).ToArray();
        Require(paths.Length==inputs.Length,"请勿重复选择同一个模组来源。");
        Require(paths.All(p => Path.IsPathFullyQualified(p) && (Directory.Exists(p) || new[] { ".zip", ".rar", ".7z" }.Contains(Path.GetExtension(p), CI))), "仅支持目录、mod.json、ZIP、7z 和 RAR");
        Require(!paths.Any(p => PairBridge.Protected(Path.GetFileName(p))), "请前往「下载中心 → 社区精选」安装陆战 AI。");
        var res = await Tool(ModTool, ["sniff", .. paths]);
        Require(!res.Rows("items").Any(i => FirstTest.Protected(i.Str("id"))), FirstTest.ReadOnly);
        Require(!res.Rows("items").Any(i => PairBridge.Protected(i.Str("id"))), "请前往「下载中心 → 社区精选」安装陆战 AI。");
        Require(!res.Rows("items").Any(i => Center.IsPatch(i.Str("id"))), "请在版本补丁分区使用签名目录，而非单独的 ZIP。");
        if(requireAll){
            var items=res.Rows("items").ToArray();
            Require(items.Length>0,"未找到可导入的模组。");
            Require(items.Length+Queue.Count<=128,"队列最多 128 个模组，请分批安装。");
            var seen=new Dictionary<string,string>(CI);
            foreach(var row in Queue)seen[row.Str("id")]=row.Str("liveFile")!=""?row.Str("liveFile"):Path.GetFileName(row.Str("source"));
            foreach(var item in items){
                string id=item.Str("id"), file=Path.GetFileName(item.Str("source"));
                if(id!=""&&seen.TryGetValue(id,out var previous))
                    throw new InvalidDataException($"模组 {id} 重复：{previous} 和 {file}。请移除其中一项。");
                Require(id!=""&&item.Str("error")==""&&item.Str("target")!="",file+" 无法添加，请检查清单。"+item.Str("error"));
                seen.Add(id,file);
            }
            foreach(string path in paths)
                Require(items.Any(i=>CI.Equals(i.Str("source"),path)||Directory.Exists(path)&&i.Str("source").StartsWith(Path.TrimEndingDirectorySeparator(path)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)),
                    Path.GetFileName(path)+" 未识别出可安装的模组。");
        }
        var prepared=new List<JsonObject>();
        foreach (var item in res.Rows("items"))
        {

            JsonNode? manifest = null;
            try
            {
                var source = item.Str("source");
                if (item.Str("error") == "" && paths.Contains(source, CI))
                {
                    if (Directory.Exists(source)) manifest = JsonNode.Parse(TextFile(Inside(source, "mod.json")));
                    else if (CI.Equals(Path.GetExtension(source), ".zip"))
                    {
                        using var zip = ZipFile.OpenRead(source);
                        var prefix = item.Str("prefix").Trim('/');
                        manifest = JsonNode.Parse(ReadEntry(zip.GetEntry(prefix == "" ? "mod.json" : prefix + "/mod.json")));
                    }
                    if (manifest.Str("id") != item.Str("id")) manifest = null;
                }
            }
            catch (Exception) {/* Non-standard containers use the original SDK description. */}
            DropPlan.CheckProtocols(manifest);
            item["tags"] = JsonSerializer.SerializeToNode(ModTags.Classify(manifest, item));
            prepared.Add(item);
        }
        foreach(var item in prepared){
            if(!requireAll&&item.Str("id")!=""&&item.Str("error")=="")Queue.RemoveAll(x=>x.Str("id")==item.Str("id"));
            Queue.Add(item);
        }
    }
    public static string Summary(JsonObject obj)
    {
        var text = new List<string> { obj.Str("message"), obj.Str("summary") };
        foreach (var (key, label) in new[] { ("added", "新增"), ("removed", "移除"), ("affected", "受影响"), ("orphanDependencies", "保留前置包"), ("warnings", "提示"), ("requiredOfficial", "所需官方文件") })
        {
            if (obj[key] is JsonArray { Count: > 0 } a) text.Add(label + "　" + string.Join("、", a.Select(v => v?.ToString())));
        }
        if (obj["accounts"] is JsonObject acc) text.Add($"涉及账号 {acc.Str("affected")} / {acc.Str("accounts")}，存档引用 {acc.Str("references")}，挂载文件 {acc.Str("loadoutFiles")}");
        if (obj.Str("officialPath") != "") text.Add("只读来源　" + obj.Str("officialPath"));
        if (obj.Flag("restartRequired")) text.Add("下次启动游戏时生效。");
        return string.Join("\n", text.Where(s => s != ""));
    }
    public static bool HashToken(string value) => !string.IsNullOrWhiteSpace(value) && !value.StartsWith('-');
    public async Task<string> Change(string op, string[] targets, Func<string, string, string[], Task<int>> ask, bool patchSwitch = false)
    {
        Require(op is "install" or "enable" or "disable" or "uninstall" && targets.Length > 0 && targets.All(HashToken), "请选择可操作的模组");
        Require(!targets.Any(FirstTest.Protected), FirstTest.ReadOnly);
        Require(op != "uninstall" || targets.Length == 1, "一次只能卸载一个模组。");
        if (op is "enable" or "disable") Require(patchSwitch ? targets.Length == 1 && Center.IsPatch(targets[0]) : !targets.Any(Center.IsPatch), "版本补丁请单独启停");
        if (op is "install" or "uninstall")
        {
            foreach (var target in targets)
            {
                var parts = target.Split('|');
                Require(op != "install" || parts.Length == 3, "需要使用原生预检返回的包标识");
                string id = op == "install" ? parts[1] : target;
                Require(!PairBridge.Protected(id) && !PairBridge.Protected(Path.GetFileName(parts[0])), "火控必须成套安装或回退，请进入下载中心。");
                Require(!Center.IsPatch(id), "请通过游戏版本补丁分区预览或回退");
                Require(!Center.Locked(id), "该模组已锁定，请先在下载中心解锁。");
            }
        }
        var args = new List<string> { op }; args.AddRange(targets); var picked = new HashSet<string>();
        while (true)
        {
            JsonObject plan;
            try { plan = await Tool(ModTool, ["preview", .. args], true); }
            catch (InvalidDataException e) when (op == "uninstall")
            {
                if (await ask("常规卸载未通过", e.Message + "\n强制卸载将移除所选模组，无法自动撤销。请先确认已有备份。\n" + string.Join("、", targets), ["仍要强制卸载"]) != 0) return "";
                string forced = Summary(await Tool(ModTool, ["force-uninstall", .. targets])); return forced == "" ? "已强制卸载" : forced;
            }
            var conflict = plan.Flag("ok") ? null : plan.Rows("conflicts").FirstOrDefault(x => x.Str("winner") == "");
            if (conflict != null)
            {
                Require(picked.Add(conflict.Str("key")), "冲突尚未解决，请先到冲突管理检查");
                var choices = conflict.Rows("candidates").ToArray();
                string Label(JsonObject x){
                    var id=x.Str("modId");
                    var row=Queue.FirstOrDefault(q=>q.Str("id")==id&&targets.Contains(q.Str("target")));
                    string source=row==null?id:row.Str("liveFile")!=""?row.Str("liveFile"):Path.GetFileName(row.Str("source"));
                    return (source==id?id:source+" ("+id+")")+" · "+x.Str("summary");
                }
                var selected = await ask("选择生效的模组", conflict.Str("target") + " " + conflict.Str("field"), choices.Select(Label).ToArray());
                if (selected < 0) return "";
                args.AddRange(["--choose", conflict.Str("key"), choices[selected].Str("modId")]); continue;
            }
            string token = plan.Str("token"); Require(plan.Flag("ok") && HashToken(token), "预览未通过，未执行操作。");
            string action = op switch { "enable" => "启用", "disable" => "停用", "install" => "安装或升级", _ => "卸载" };
            var resources=await LivePreview(op,targets);
            var pending=plan.Rows("mods").Where(m=>m.Flag("enabled")&&!m.Flag("active") && m["waitingFor"] is JsonArray { Count: > 0 } &&
                targets.Any(t=>CI.Equals(op=="install"?t.Split('|')[1]:t,m.Str("id"))))
                .Select(m=>m.Str("id")+"：缺少 "+string.Join("、",m["waitingFor"]!.AsArray().Select(n=>n?.ToString())))
                .ToArray();
            var waitNote=pending.Length==0?"":"依赖未满足，启用后仍需等待资源。\n"+string.Join("\n",pending)+"\n";
            var title=resources==null?action+"模组":"安装并启用资源";
            try
            {
                if(op=="install") InstallReview=Review(plan,targets,waitNote,resources);
                if (await ask(title, waitNote + Summary(plan) + "\n" + (resources??string.Join("\n", targets.Select(t => t.Split('|')[0]))),
                    [resources==null?"确认"+action:"安装并启用"]) != 0) return "";
            }
            finally { InstallReview=null; }
            if(resources!=null)await LivePreview(op,targets);
            var summary = Summary(await Tool(ModTool, ["apply", .. args, "--token", token])); return summary.Length == 0 ? "已提交模组变更" : summary;
        }
    }
}
