using Microsoft.Win32;
using System.Windows;
namespace Wop;

sealed partial class Shell
{
    OpenWt? open;
    TaskCompletionSource<int>? prompt;
    string question = "";

    async Task<int> Ask(string title, string details, string[] buttons)
    {
        question = Guid.NewGuid().ToString("N");
        prompt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        details=Reports.Clean(details);
        Send(new { type = "question", title=Reports.Clean(title), details, buttons=buttons.Select(Reports.Clean).ToArray(), question, review = open?.InstallReview,reportId=RegisterReport(details) });
        try
        {
            int answer = await prompt.Task;
            Require(answer >= -1 && answer < buttons.Length, "选择已失效");
            return answer;
        }
        finally { prompt = null; question = ""; }
    }
    async Task ScanOpen(Game g, bool readSettings = true)
    {
        if (open == null || !CI.Equals(open.Root, g.Root)) { open?.TrimLive(true); open?.Visits.Dispose(); open?.Fixes.Dispose(); open = new OpenWt(g, smokeResult == null ? null : smokeResult + ".isolated-prefs"); if(smokeResult==null) open.Visits.Watch(g.Root); }
        if (smokeResult == null && Fixes.Supported(open) && File.Exists(open.At("work/release-263.lock"))) await open.Fixes.Refresh(open);
        Title = CrewUpdate.Title + (CrewUpdate.IsBeta ? "  ·  测试版" : "");
#if STATION_ISOLATED
        Title+=" · 隔离测试版";
#endif
        state = open.Info();
        if (smokeResult == null && !state.Running && !state.Recovery) { await open.Refresh(); if (readSettings) { await open.Quick.Read(open); await open.Station.Refresh(open); } }
        state = open.Info();
        mods = ReadMods(open);
    }
    static List<ModInfo> ReadMods(OpenWt open)
    {
        return open.Library.Rows("mods").Select(m => new ModInfo(m.Str("id"), m.Str("name"), m.Str("version"), m.Str("author"),
            string.IsNullOrEmpty(m.Str("repo")) ? null : m.Str("repo"), m.Flag("enabled"), m.Flag("builtin"), m.Str("source"), null,
            m.Str("error") == "" ? null : m.Str("error"), [])).ToList();
    }
    OpenLaunchView? launch;
    bool externalClient;

    void ShowLaunch(OpenLaunchView next)
    {
        if (!IsLoaded || next == launch) return;
        bool first = launch == null;
        launch = next;
        state = state! with { Running = next.Active };
        if (first) Display();
        else Send(new { type = "launch", launch = next });
    }

    async Task<bool> LaunchOpen(OpenWt ctx)
    {
        Require(launch == null,"正在启动，请稍候。");
        ctx.Available();
        Require(Fixes.Supported(ctx) || (!File.Exists(ctx.At("work/" + Station.CumulativeId + "/installed.json")) && ctx.Manifest.Str("openwtVersion") != "1.0.2"), "补丁构建不匹配，无法启动");
        using var lease = Fixes.Supported(ctx) ? new Fixes.LaunchLease() : null;
        var monitor = new OpenLaunch(ctx.Root);
        var clock = Stopwatch.StartNew();
        int Elapsed() => (int)clock.Elapsed.TotalSeconds;
        bool minimized = false, released = false;
        try
        {
            ShowLaunch(monitor.Initial(lease != null,Elapsed()));
            if (lease != null)
            {
                ctx.Recent!.Stage=LaunchDiagnostics.Phase.Patch;
                var patch = ctx.Fixes.Refresh(ctx,true);
                while (!patch.IsCompleted && IsLoaded)
                {
                    await Task.WhenAny(patch,Task.Delay(1000));
                    ShowLaunch(monitor.Initial(true,Elapsed()));
                }
                await patch;
                ctx.Recent.Stage=LaunchDiagnostics.Phase.Pair;
            }
            if(!IsLoaded)return false;
            if (ExistingPair.Present(ctx))
            {
                ShowLaunch(monitor.Initial(false, Elapsed()) with { Label = "核对陆战 AI 配套" });
                if(!IsLoaded)return false;
            }
            ShowLaunch(monitor.Initial(false,Elapsed()) with { Label="检查模组兼容性" });
            var entry=await ctx.PrepareDirect(Ask);
            if(entry==null||!IsLoaded||ctx!=open)return false;
            ShowLaunch(monitor.Initial(false,Elapsed()));
            ctx.Recent=monitor.Run;
            monitor.Run.Recognized=Fixes.Supported(ctx);
            using var process = Process.Start(entry) ?? throw new IOException("OpenWT 启动失败");
            var ended = process.WaitForExitAsync();
            while (IsLoaded)
            {
                if (!released && (File.Exists(ctx.At("work/offline263-active.request")) || File.Exists(ctx.At("work/release-263.lock"))))
                {
                    lease?.Dispose();
                    released = true;
                }
                var next = await Task.Run(() => monitor.Sample(Elapsed(),OpenLaunch.ClientActive(ctx.Root)));
                if(!IsLoaded)return true;
                ShowLaunch(next);
                if (next.Active && !minimized && ctx.Settings.Values["min"] == "yes")
                {
                    WindowState = WindowState.Minimized;
                    minimized = true;
                }
                if (ended.IsCompleted)
                {
                    await ended;
                    // Some wrappers exit before their client. Keep the launch guard
                    // and do not restore the window over a live game.
                    if(!next.Active)break;
                    await Task.Delay(1000);
                }
                else await Task.WhenAny(ended,Task.Delay(next.Active?2000:1000));
            }
            if(!IsLoaded)return true;
            if(monitor.ExitProblem(process.ExitCode) is {} problem)throw new LaunchProblem(problem);
            ShowLaunch(monitor.Finishing());
            return true;
        }
        catch
        {
            if (IsLoaded && launch != null) ShowLaunch(monitor.Failure());
            throw;
        }
        finally
        {
            launch = null;
            if (minimized && IsLoaded) WindowState = WindowState.Normal;
        }
    }
    async Task<string?> OpenAction(Command c, string[] dropped, CancellationToken token)
    {
        var ctx = open!;
        if(c.Action is "owRepairEnv" or "owUndoEnv"){
            Require(c.Id==null && c.Value==null && !c.On && dropped.Length==0,"修复操作不接收文件或参数。");
            await RepairEnvironment(ctx,c.Action=="owUndoEnv",token);
            return null;
        }
        if(c.Action=="owCleanupAi")
        {
            Require(c.Id==null && c.Value==null && !c.On,"无效的卸载请求。");
            return await FinishAiRemoval(ctx,token,true)??"状态已变化，请刷新模组后重试。";
        }
        if(c.Action is "owCheck" or "start" && await FinishAiRemoval(ctx,token,false) is string handled)return handled;
        if(c.Action is "owCheck" or "start")ctx.Begin(c.Action=="start"?LaunchDiagnostics.Mode.Start:LaunchDiagnostics.Mode.Manual);
        var key = c.Id ?? ""; var value = c.Value ?? "";
        if (c.Action.StartsWith("fix", StringComparison.Ordinal))
        {
            Require((c.Id == null || c.Action == "fixOnline") && c.Value == null && !c.On && Fixes.Supported(ctx), "无效的补丁请求");
            var fixes = ctx.Fixes;
            void Report(string label) => Progress(label,-1,c.Action is "fixOnline" or "fixForce");
            fixes.Stop=token;
            fixes.Stage=Report;
            fixes.Fetch=release=>FetchPatch(fixes,release,c.Id,token);
            try
            {
                if (c.Action == "fixBuiltin")
                {
                    var previous = fixes.BuiltinSuccess;
                    var result = await fixes.InstallBuiltin(ctx, Ask, Report);
                    if (previous != fixes.BuiltinSuccess && fixes.OnBuiltin) _ = DiscoverPatch(ctx);
                    return result;
                }
                if (c.Action == "fixStatus")
                {
                    Progress("读取版本补丁状态"); await fixes.Refresh(ctx); return null;
                }
                if (c.Action is "fixOffline" or "fixOnline" or "fixForce")
                {
                    string? folder = null;
                    if (c.Action == "fixOffline")
                    {
                        var picker = new OpenFolderDialog { Title = "选择包含 fixes-catalog.json、签名和补丁 ZIP 的目录" };
                        if (picker.ShowDialog(this) != true) return null;
                        folder = picker.FolderName;
                    }
                    Report(folder==null?"检查补丁更新":"检查离线附件"); await fixes.Check(ctx, folder,c.Action=="fixForce"); return null;
                }
                var op = c.Action switch { "fixInstall" => "install", "fixUndo" => "uninstall", "fixRecover" => "recover", _ => throw new IOException("无效的补丁操作") };
                Progress("检查本地补丁");
                return await fixes.Change(ctx, op, Ask, Report);
            }
            catch(OperationCanceledException){return "已取消下载";}
            catch(Exception ex) when (c.Action is "fixOnline" or "fixForce" or "fixOffline" && fixes.Retryable && ex is IOException or InvalidDataException){return ex.Message;}
            finally { fixes.Fetch=null;fixes.Stage=null;fixes.Stop=default; state = ctx.Info(); }
        }
        if (c.Action.StartsWith("hq", StringComparison.Ordinal)) return await ResourceAction(ctx, c);
        if (ctx.Hq.Pending(ctx) && c.Action != "owRecover") throw new IOException("请先恢复高清资源操作。");
        if (c.Action.StartsWith("quick-", StringComparison.Ordinal)) return await QuickAction(ctx, c);
        if (c.Action.StartsWith("st-", StringComparison.Ordinal)) return await StationAction(ctx, c);
        if (c.Action.StartsWith("hub", StringComparison.Ordinal)) return await CenterAction(ctx, c, token);
        if(c.Action=="owVehicle")
        {
            ctx.Available();
            var picker=new OpenFileDialog { Title="整理 OpenWT 载具 ZIP", Filter="本地载具包|*.zip" };
            if(picker.ShowDialog(this)!=true)return null;
            Progress("检查载具包结构");
            var result=await ctx.EnqueueVehicle(picker.FileName,Ask,token);
            if(result!="已取消")Send(new{type="drop-page",target="queue"});
            return result;
        }
        if(c.Action=="owDrop"){
            Require(c.Id==null&&c.Value==null&&!c.On,"拖放参数无效");
            return await DropOpen(ctx,dropped,token);
        }
        if (c.Action == "owAdd" || c.Action == "owDir")
        {
            ctx.Available(); string[] paths = dropped;
            if (c.Action == "owDir")
            {
                var pick = new OpenFolderDialog { Title = "选择已解压的模组目录" };
                if (pick.ShowDialog(this) != true) return null; paths = [pick.FolderName];
            }
            if (c.Action == "owAdd")
            {
                var pick = new OpenFileDialog { Title = "添加到安装队列", Multiselect = true, Filter = "模组、资源或瞄具|*.zip;*.7z;*.rar;*.blk;mod.json|瞄具|*.blk;*.zip" };
                if (pick.ShowDialog(this) != true) return null; paths = pick.FileNames;
            }
            if (paths.Any(DropPlan.FireCandidate) || paths.Any(x=>CI.Equals(Path.GetExtension(x),".zip")||CI.Equals(Path.GetExtension(x),".blk"))) return await DropOpen(ctx, paths, token);
            Progress("检查模组格式和依赖"); await ctx.Enqueue(paths,true); return "已读取安装队列";
        }
        if (c.Action == "owRemove")
        {
            ctx.Queue.RemoveAt(int.Parse(key)); ctx.TrimLive(); return null;
        }
        if (c.Action == "owSave")
        {
            ctx.Available(); ctx.Settings.Save(key, value); return "已保存，下次启动游戏时生效";
        }
        if (c.Action == "owCheck")
        {
            Progress("检查 OpenWT 环境与模组");
            ctx.Available();
            if(Fixes.Supported(ctx)){ctx.Recent!.Stage=LaunchDiagnostics.Phase.Patch; await ctx.Fixes.Refresh(ctx,true); ctx.Recent.Stage=LaunchDiagnostics.Phase.Pair;}
            if (ExistingPair.Present(ctx)) await ExistingPair.BeforeLaunch(ctx);
            var report = await ctx.Preflight();
            await Ask("环境检查通过", report, []); return null;
        }
        if (c.Action == "start")
        {
            if(!await LaunchOpen(ctx))return "已取消启动";
            if (IsLoaded) await Scan();
            return "已退出 OpenWT，设置已重新读取";
        }
        if (c.Action == "owDecals")
        {
            ctx.Available(); var exe = ctx.At("OpenWT贴花管理器.exe");
            using var p = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = ctx.Root, UseShellExecute = true });
            return "已打开 OpenWT 贴花管理器";
        }
        if (c.Action == "owGit")
        {
            updates.Clear(); hints.Clear(); await Check(true, token); return hints.GetValueOrDefault("mods");
        }
        if (c.Action == "owGithubFile")
        {
            Require(!FirstTest.Protected(key), FirstTest.ReadOnly);
            Require(!PairBridge.Protected(key) && !ctx.Center.Locked(key) && !ctx.Center.IsPatch(key), "请在下载中心管理锁定版本和配套模组。");
            ctx.Available();
            var mod = mods.Single(x => x.Id == key && x.Repo != null && !x.Builtin);
            var r = updates["mod:" + key];
            Require(r.Repo == mod.Repo && r.Asset == key + ".zip", "更新来源改变，请重新检查");
            if (await Ask("下载社区模组", r.Repo + "\n" + r.Asset + "   " + r.Tag + "\n" + r.Notes, ["下载并预检"]) != 0) return null;
            var file = Path.Combine(Home, Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                Progress("连接 GitHub", 0, true); await Feed.Download(r, file, n => Progress("下载模组", n, true), token); Progress("预检社区模组");
                using (var z = ZipFile.OpenRead(file))
                {
                    var doc = JsonNode.Parse(ReadEntry(z.GetEntry("mod.json")));
                    Require(doc.Str("id") == key && doc.Str("version") == r.Version && Feed.Repository(doc.Str("github")) == r.Repo, "包内 ID、版本或来源不匹配");
                }
                var sniff = await ctx.Tool(OpenWt.ModTool, ["sniff", file]);
                var item = sniff.Rows("items").Single();
                Require(item.Str("id") == key && item.Str("error") == "", "模组校验失败 " + item.Str("error"));
                writing = true; return await ApplyOpen(ctx, "install", [item.Str("target")]);
            }
            finally { if (File.Exists(file)) File.Delete(file); }
        }
        if (c.Action == "owInstall")
        {
            var batch = (key == "all" ? ctx.Queue.ToArray() : [ctx.Queue[int.Parse(key)]]);
            Require(batch.All(q=>q.Str("error")==""&&q.Str("target")!=""),"请先移除无效项，再整批安装。");
            return await ApplyOpen(ctx, "install", batch.Select(x => x.Str("target")).ToArray(), batch);
        }
        if (c.Action == "owRecover")
        {
            ctx.Available(true);
            if (ctx.Hq.Pending(ctx)) return await ResourceAction(ctx, new Command("hqRecover"));
            if (PairBridge.Recovery(ctx))
            {
                if (await Ask("恢复火控配套事务", "只处理地勤站火控工具的未完成事务。请确认原操作已结束。", ["恢复"]) != 0) return null;
                await PairBridge.Run(ctx, "recover"); await Scan(); return "配套事务已恢复";
            }
            if (Standalone.Pending(ctx)) return await StandaloneRestore(ctx, true);
            if (await Ask("恢复中断事务", "使用 OpenWT 原有恢复工具处理上次未完成的模组或差分更新。", ["恢复"]) != 0) return null;
            if (Directory.Exists(ctx.At("work/update-txn"))) await ctx.Tool(OpenWt.DeltaTool, ["recover"]);
            if (Directory.Exists(ctx.At("work/mod-runtime/pending-change"))) await ctx.Tool(OpenWt.ModTool, ["recover"]);
            open?.TrimLive(true); open?.Visits.Dispose(); open?.Fixes.Dispose();open = null; await Scan(); return "已完成恢复";
        }
        if (c.Action == "owRestoreStandalone")
        {
            Require(Standalone.CanRestore(ctx) && !ctx.Blocked, "没有可回退的独立升级");
            return await StandaloneRestore(ctx, false);
        }
        if (c.Action == "owDelta") return await Delta(ctx);
        if (c.Action == "owExport")
        {
            Progress("正在导出本地基线"); var r = await ctx.Tool(OpenWt.DeltaTool, ["export"]);
            await Ask("基线报告", r.Str("message") + "\n" + r.Str("file"), []); return null;
        }
        var list = ctx.Library.Rows("mods").ToArray();
        if (c.Action == "owAll")
        {
            var chosen = key.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
            string[] ids = list.Where((x, i) => chosen.Contains(i)).Where(x => !FirstTest.Protected(x.Str("id"))).Where(x => !ctx.Center.IsPatch(x.Str("id")) && !x.Flag("builtin") && !x.Flag("readOnly") && !x.Flag("missing") && x.Str("id") != "" &&
                (c.On ? !x.Flag("enabled") : x.Flag("enabled") || x["waitingFor"] is JsonArray { Count: > 0 })).Select(x => x.Str("id")).ToArray();
            if (ids.Length == 0) return "当前选择无需变更";
            Require(ids.Length <= 256, "请缩小筛选范围，每次最多操作 256 个模组");
            return await ApplyOpen(ctx, c.On ? "enable" : "disable", ids);
        }
        string[] args;
        if (c.Action is "owToggle" or "owUninstall" or "owOrder")
        {
            var item = list[int.Parse(key)]; var id = item.Str("id");
            Require(!FirstTest.Protected(id), FirstTest.ReadOnly);
            Require(!ctx.Center.IsPatch(id), "请使用游戏版本补丁分区");
            Require(!item.Flag("builtin") && !item.Flag("readOnly"), "此项不可修改");
            if (c.Action == "owUninstall")
            {
                Require(!PairBridge.Protected(id) && !PairBridge.Protected(item.Str("source")) && !ctx.Center.Locked(id), "配套或锁定的模组不能单独卸载。");
                var target = item.Str("uninstallTarget"); if (target == "") target = id != "" ? id : "@source:" + item.Str("source");
                return await ApplyOpen(ctx, "uninstall", [target]);
            }
            Require(id != "" && !item.Flag("missing"), "请先补回缺失模组");
            if (c.Action == "owToggle") return await ApplyOpen(ctx, item.Flag("enabled") ? "disable" : "enable", [id]);
            Require(value is "up" or "down", "方向无效"); args = ["order", id, value];
        }
        else if (c.Action == "owPreset")
        {
            Require(key is "save" or "apply" or "delete" && OpenWt.HashToken(value) && value.Length <= 80, "预设名称无效");
            var old = ctx.Library.Rows("presets").FirstOrDefault(x => x.Str("name") == value);
            Require(key == "apply" || !old.Flag("builtin"), "不能修改内置预设");
            if ((key == "delete" || key == "save" && old != null) && await Ask("确认预设操作", (key == "delete" ? "删除" : "覆盖") + "预设「" + value + "」？已安装的模组将保留。", ["确认"]) != 0) return null;
            if (key == "apply")
            {
                ctx.Center.CheckPreset(ctx, value);
                if (value == "all" || (value != "vanilla" &&
                    Parse<JsonObject>(TextFile(ctx.At("Mod/config.json")))["presets"]?[value]?["enabled"]?.AsArray().Any(x=>x?.ToString()=="wop.fc")==true))
                    ExistingPair.RequireMutable(ctx);
            }
            args = ["preset", key, value];
        }
        else if (c.Action == "owResolve")
        {
            var issue = ctx.Library.Rows("conflicts").ElementAt(int.Parse(key)); var k = issue.Str("key");
            args = value == "clear" ? ["resolve", "--clear", k] : ["resolve", k, issue.Rows("candidates").ElementAt(int.Parse(value)).Str("modId")];
        }
        else if (c.Action == "owWarm") { ExistingPair.RequireMutable(ctx); args = ["compose", "--warm"]; }
        else throw new InvalidOperationException("OpenWT 不支持此项操作");
        Progress(c.Action == "owWarm" ? "正在合成模组缓存" : "正在更新模组配置");
        var changed = await ctx.Tool(OpenWt.ModTool, args);
        await Scan(); return OpenWt.Summary(changed) is { Length: > 0 } text ? text : "操作已完成";
    }
    async Task<string?> ApplyOpen(OpenWt ctx, string action, string[] targets, JsonObject[]? batch = null)
    {
        Progress("核对依赖、冲突与存档引用");
        bool enablePair=action=="enable" && targets.Any(PairBridge.Protected);
        if (enablePair) { if(TrialAi.Current(ctx)) TrialAi.VerifyCurrent(ctx); else ExistingPair.RequireMutable(ctx); }
        var result = await ctx.Change(action, targets, async (t, b, buttons) =>
        {
            var n = await Ask(t, b, buttons);
            if (n >= 0 && enablePair) { if(TrialAi.Current(ctx)) TrialAi.VerifyCurrent(ctx); else ExistingPair.RequireMutable(ctx); }
            if (n >= 0) Progress("正在提交并校验模组"); return n;
        });
        if (result == "") return null;
        if (batch != null) foreach (var item in batch) ctx.Queue.Remove(item);
        ctx.TrimLive(); updates.Clear(); hints.Clear(); await Scan(); return result;
    }
    async Task<string?> DropOpen(OpenWt ctx,string[] paths,CancellationToken token){
        ctx.Available();
        Progress("识别本地资源包");
        var item=await Task.Run(()=>DropPlan.Resolve(paths),token);
        token.ThrowIfCancellationRequested();
        ctx.Available();
        if(item.Page=="ztz")return KnownZtz.Guide;
        Send(new{type="drop-page",target=item.Page is "fire" or "r5"?"center":item.Page=="live"?"queue":item.Page});
        switch(item.Page){
            case "r5": return await CenterAction(ctx,new("hubR5"),token,item.Source);
            case "fire": return await InstallFire(ctx,item.Fire!,token);
            case "patches":
                try{return await ctx.Fixes.Import(ctx,item.Parts,Ask,s=>Progress(s),token);}
                finally{state=ctx.Info();}
            case "update":return await Delta(ctx,item.Source);
            case "hq":
                return await ResourceAction(ctx,new("hqPick"),item.Source);
            case "center":
                return await CenterAction(ctx,new("hubOffline"),token,item.Source);
            case "authors":
                Progress("核对作者清单与附件");
                await authors.Preview(item.Source,token);
                Send(new{type="author-state",featured=false,shelf=authors.View()});
                return "已读取作者离线目录";
            case "live":
                Progress("识别 WT Live 资源并进行原生预检");
                if(!await ctx.EnqueueSights(paths,names=>AskScope(ctx,names),token,item,s=>Progress(s)))return "已取消添加";
                return "资源已加入队列，确认后安装并启用。";
            case "queue":
                if(item.WrappedBatch.Length>0)return await ctx.EnqueueMixed(paths,item,Ask,names=>AskScope(ctx,names),s=>Progress(s),token);
                if(item.WrappedVehicle)return await ctx.EnqueueVehicle(item.Source,Ask,token);
                Progress("检查模组格式和依赖");
                await ctx.Enqueue(paths,true);
                return "已读取安装队列";
            default:throw new InvalidDataException("无法识别资源包。");
        }
    }
    async Task<string?> Delta(OpenWt ctx,string? target=null)
    {
        ctx.Available();
        if(target==null){
        var picker = new OpenFileDialog { Filter = "OpenWT 独立升级 ZIP、差分包或索引|*.zip;*.openwt;*.openwtidx;*.wop;*.wopidx|独立升级包|*.zip|原生差分与索引|*.openwt;*.openwtidx;*.wop;*.wopidx" };
        if (picker.ShowDialog(this) != true) return null;
        target = picker.FileName;
        }
        if (CI.Equals(Path.GetExtension(target), ".zip")) return await StandaloneUpdate(ctx, target);
        if (target.EndsWith("idx", StringComparison.OrdinalIgnoreCase))
        {
            if (await Ask("接收差分包", "从索引旁的同名文件分块读取。已校验的进度会保留。", ["接收"]) != 0) return null;
            Progress("校验差分包索引"); target = (await ctx.Tool(OpenWt.DeltaTool, ["fetch", target])).Str("file");
        }
        string[] source = [];
        while (true)
        {
            Progress("核对差分包和本地文件");
            var plan = await ctx.Tool(OpenWt.DeltaTool, ["preview", target, .. source], true);
            if (plan.Flag("needEngine")) throw new IOException("本次更新需要发布者提供的运行组件。" + plan.Str("message"));
            if (plan.Flag("needOfficial"))
            {
                if (await Ask("需要官方客户端", plan.Str("message") + "\n选择只读的官方客户端目录。", ["选择目录"]) < 0) return null;
                var folder = new OpenFolderDialog { Title = "选择官方客户端（只读）" };
                if (folder.ShowDialog(this) != true) return null;
                source = ["--official", folder.FolderName]; continue;
            }
            if (plan.Flag("alreadyApplied")) return plan.Str("message");
            Require(plan.Flag("ok") && OpenWt.HashToken(plan.Str("token")), "未获得有效的差分预览凭据");
            if (plan.Str("officialPath") != "" && plan["officialFiles"]?.GetValue<int>() > 0) source = ["--official", plan.Str("officialPath")];
            if (await Ask("应用 OpenWT 差分包", Path.GetFileName(target) + "\n" + OpenWt.Summary(plan) + "\n\n差分包可能更新原启动程序。仅安装可信包。" + (ctx.Manifest.Str("openwtVersion") == "1.0.1" ? "如有本地语言修复，请先按维护记录恢复原包。" : "请勿装回旧版语言包。"), ["确认更新"]) != 0) return null;
            Progress("OpenWT 正在安装差分包，请勿关闭");
            var result = await ctx.Tool(OpenWt.DeltaTool, ["apply", target, "--token", plan.Str("token"), .. source]);
            open?.TrimLive(true); open?.Visits.Dispose(); open?.Fixes.Dispose();open = null; updates.Clear(); hints.Clear(); await Scan(); return OpenWt.Summary(result);
        }
    }
}
