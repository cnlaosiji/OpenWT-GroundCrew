using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Wop;

record Settings(string Folder = "", string Source = "", bool CheckMods = false);
record Command(string Action, string? Id = null, string? Value = null, bool On = false);

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
#if CATALOG_TEST
        if(args is [var mode,var root,var inputs,var outputFile] && mode is "--catalog-test" or "--catalog-undo" or "--catalog-preview" or "--catalog-native" or "--catalog-checks" or "--catalog-patch")return CatalogLab.Run(root,inputs,outputFile,mode).GetAwaiter().GetResult();
        if(args is not ["--smoke",_,_] || !File.Exists(Path.Combine(args[1],"groundcrew.fixture")))return 2;
#endif
        if (args is ["--gc-swap"])
        {
            Environment.SetEnvironmentVariable(Rescue.RestartFlag, "1");
            return CrewSwap.Run();
        }
#if GROUND_LAB
        if(args is ["--lab-cycle"])return LabSource.Cycle().GetAwaiter().GetResult();
        if(args is ["--gc-health"] && File.Exists(Path.Combine(AppContext.BaseDirectory,"lab-fail-health")))return 7;
#endif
        bool probe = args is ["--gc-health"];
        if (probe) _ = Task.Run(async () => { await Task.Delay(42000); Environment.Exit(6); });
#if DEBUG
        if (args is ["--openwt-fixture", var fixture, var output]) return OpenTests.Run(fixture, output).GetAwaiter().GetResult();
#endif
#if DEBUG || GROUND_LAB || CATALOG_TEST || STATION_ISOLATED
        if (args is ["--self-test", var result]) return File.Exists(result) ? 2 : Tests.Run(result);
        bool smoke = args is ["--smoke", _, _];
        if (smoke && File.Exists(args[2])) return 2;
#else
        bool smoke = false;
#endif
        if (args.Length != 0 && !probe && !smoke) return 2;
        var mutex = probe || smoke ? CrewUpdate.Gate + ".Probe." + Environment.ProcessId : CrewUpdate.Gate;
#if DEBUG
        if (smoke) mutex += ".Smoke." + Environment.ProcessId;
#endif
        using var gate = new Mutex(true, mutex, out bool first);
        if (!first) { if (!smoke) MessageBox.Show("启动器已经打开。"); return 1; }
        try
        {
            #if GROUND_BETA && !STATION_ISOLATED && !GROUND_LAB && !CATALOG_TEST
            if (Rescue.TryRestore(args.Length)) return 0;
#endif
            var app = new Application();
            app.DispatcherUnhandledException += (s, e) => { e.Handled = true; if (probe || smoke) { if (smoke) File.WriteAllText(args[2], e.Exception.ToString()); app.Shutdown(5); return; } Reports.Native("启动器错误","当前操作被中断，结果尚未确认。请刷新状态后再试。",e.Exception.ToString()); };
#if STATION_ISOLATED
            string isolated=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","test","fixture"));
            Isolation.Check(isolated);
            return app.Run(new Shell(isolated,smoke?args[2]:null,probe));
#else
            return app.Run(new Shell(smoke ? args[1] : null, smoke ? args[2] : null, probe));
#endif
        }
        catch (Exception ex)
        {
            if (probe) return 5;
            if (smoke) File.WriteAllText(args[2], ex.ToString()); else Reports.Native("启动器未能启动","地勤站未能打开。请检查程序目录权限和运行环境。",ex.ToString());
            return 1;
        }
    }
}

sealed partial class Shell : Window
{
    const string Page = "https://wop.local/index.html";
    static string Home => CrewUpdate.Home;
    static string Prefs => Path.Combine(Home, "settings.json");
    readonly WebView2 web = new();
    readonly string? smokeResult;
    Settings prefs = new();
    Game? game;
    bool busy, writing, waitingStart, refreshingMods;
    CancellationTokenSource? cts;
    readonly Dictionary<string, Release> updates = new();
    readonly Dictionary<string, string> hints = new();
    List<ModInfo> mods = [];
    Installation? state;
    public Shell(string? root, string? result, bool probe = false)
    {
        health = probe; smokeResult = result; LoadCrew();
        if (health || result != null) { Opacity = 0; ShowActivated = false; ShowInTaskbar = false; }
        if (!health && File.Exists(Prefs) && result == null)
        {
            try { prefs = Parse<Settings>(TextFile(Prefs)); } catch { prefs = new(); }
        }
        if (!health && root != null) game = new Game(root); // explicit isolated / smoke root
        Title = CrewUpdate.Title + (CrewUpdate.IsBeta ? "  ·  测试版" : ""); Width = 1380; Height = 860; MinWidth = 920; MinHeight = 730;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; if (smokeResult != null) ShowInTaskbar = false;
        if (SystemParameters.WorkArea.Width < Width || SystemParameters.WorkArea.Height < Height) WindowState = WindowState.Maximized;
        MinHeight = Math.Min(MinHeight, SystemParameters.WorkArea.Height); MinWidth = Math.Min(MinWidth, SystemParameters.WorkArea.Width);
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(13, 19, 26));
        Content = web; Loaded += async (_, _) => await Init();
        Closing += (_, evt) => { if (writing) { evt.Cancel = true; return; } cts?.Cancel(); };
        Closed += (_, _) => { mirror.Reset(); CancelPatchDiscovery(); StopCrew(); open?.TrimLive(true); open?.Visits.Dispose(); open?.Fixes.Dispose(); prompt?.TrySetResult(-1); web.Dispose(); };
    }
    async Task Init()
    {
        try
        {
            var webFolder = Path.Combine(Home, "WebView");
            if (smokeResult != null) webFolder = smokeResult + ".WebView";
            if (health) webFolder = Path.Combine(Home, "HealthView");
            var env = await CoreWebView2Environment.CreateAsync(null, webFolder);
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false; core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false; core.Settings.AreHostObjectsAllowed = false;
            core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                e.Response = e.Request.Uri == Page
                 ? env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Resource("wop.html"))), 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                 : env.CreateWebResourceResponse(null, 404, "Not Found", "");
            };
            core.WebMessageReceived += async (_, e) =>
            {
                if (e.Source != Page) return;
                try
                {
                    var command = Parse<Command>(e.WebMessageAsJson);
                    var drop = command.Action == "owDrop" ? e.AdditionalObjects?.Cast<CoreWebView2File>().Select(x => x.Path).ToArray() : null;
                    var receivedFor=open;
                    // Return from WebView2's event before showing a native modal dialog.
                    await Task.Yield();
                    if (IsLoaded && command.Action=="owDrop" && receivedFor!=open)
                    {
                        Send(new{type="drop-rejected",message="游戏目录已改变，请重新拖入文件"});
                        return;
                    }
                    if (IsLoaded) await Handle(command, drop);
                }
                catch (Exception ex) { Failure(ex); }
            };
            core.Navigate(Page); if (smokeResult == null && !health) _ = Watch();
        }
        catch (Exception ex) { if (health) { Application.Current.Shutdown(5); return; } if (smokeResult != null) File.WriteAllText(smokeResult, ex.ToString()); else Reports.Native("启动器界面无法打开","请修复 Microsoft Edge WebView2 运行环境后重试。",ex.ToString(),this); Close(); }
    }
    void Send(object data)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(() => Send(data)); return; }
        if (IsLoaded) web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(data, Json));
    }
    void Progress(string label, int percent = -1, bool cancel = false) => Send(new { type = "busy", label, percent, cancel });
    void Failure(Exception e)
    {
        string message = e is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 }
            ? "已取消启动游戏" : e is OperationCanceledException ? "操作已取消或请求超时" : e.Message;
        if (health) { Application.Current.Shutdown(5); return; }
        if (smokeResult != null) { File.WriteAllText(smokeResult, e.ToString()); Close(); return; }
        if (open != null) message = OpenWt.Diagnostic(message);
        message=Reports.Clean(message);
        var raw=e is LaunchProblem && open?.Recent is {} recent
            ? recent.Render()+open.EnvironmentLog() : Reports.Clean(e.ToString());
        var details=raw.Contains(message,StringComparison.Ordinal)?raw:message+"\n"+raw;
        Send(new { type = "error", message, diagnostic=e is LaunchProblem,details,reportId=RegisterReport(details) });
    }
    void Display(string? message = null,string? operation=null)
    {
        var report=operation is "owRepairEnv" or "owUndoEnv"?open?.RepairReport:null;
        var environment=report==null?null:new {report.Title,report.Summary,report.Details,report.CanUndo,report.Recovery,reportId=RegisterReport(report.Details)};
        externalClient = launch == null && open != null && state?.Running == true && OpenLaunch.ClientActive(open.Root);
        message=message==null?null:Reports.Clean(message);
        var reportId=message!=null && (message.Length>88 || message.Contains('\n') ||
            operation is "owInstall" or "owUninstall" or "hubInstall" or "hubPatchInstall" or "fixInstall" or "fixUndo" or "fixRecover" or "owRecover" or "fixOnline" or "fixForce" or "fixOffline" or "fixBuiltin" or "owDelta" or "hubRollback") ? RegisterReport(message):null;
        Send(new { type = "state", operation, environment, reportId, crew = CrewView(), open = open?.Snapshot(), state, mods, updates, hints,
            prefs.Source, prefs.CheckMods, message, waitingStart = waitingStart || launch is {Active:false}, launch, externalClient });
    }
    internal static IEnumerable<string> StartupRoots(string? saved, string local)
    {
        var seen = new HashSet<string>(CI);
        foreach (var path in new[] { saved, local })
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) continue;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
            catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { continue; }
            if (seen.Add(full) && (OpenWt.Detect(full) || Game.Valid(full))) yield return full;
        }
    }
    void ClearSelection()
    {
        var previous = open;
        open = null; game = null; state = null; mods = []; launch = null;
        waitingStart = false; updates.Clear(); hints.Clear();
        previous?.TrimLive(true); previous?.Visits.Dispose(); previous?.Fixes.Dispose();
    }
    async Task InitialScan()
    {
        if (game != null || smokeResult != null) { await Scan(); return; }
        Exception? failed = null;
        foreach (var path in StartupRoots(prefs.Folder, AppContext.BaseDirectory))
        {
            try
            {
                game = new Game(path);
                await Scan();
                _ = open?.Snapshot();
                return;
            }
            catch (Exception e) when (e is not (OutOfMemoryException or OperationCanceledException))
            {
                failed = e;
                ClearSelection();
            }
        }
        if (failed != null) throw new InvalidDataException("无法读取游戏目录，请重新选择。\n" + failed.Message, failed);
    }
    async Task Scan()
    {
        if (game == null) { state = null; mods = []; return; }
        var selected=game.Root;
        var native=OpenWt.Detect(selected);
        var art=await Task.Run(()=>LocalArt.Load(selected,native));
        Send(new {type="local-art", root=selected, art.Images, art.Missing});
        if (native) { await ScanOpen(game); return; }
        open?.TrimLive(true); open?.Visits.Dispose(); open?.Fixes.Dispose();open = null; Title = CrewUpdate.Title + (CrewUpdate.IsBeta ? "  ·  测试版" : "");
        state = await Task.Run(game.Inspect);
        mods = [];
        if (state.Ready)
        {
            try { mods = await Task.Run(game.Mods); }
            catch (Exception e) { hints["mods"] = e.Message; }
        }
    }
    bool Confirm(string title, string detail) => title is "确认安装增强补丁" or "确认安装模组" or "从 GitHub 下载" or "恢复补丁文件"
        ? Reports.Native(title,string.Join("\n",detail.Split('\n').Where(l=>!l.StartsWith("SHA-256")&&(l.Contains("备份")||l.Contains("替换")||l.Contains("来源")||l.Contains("确认")||l.Contains("目录")||l.Contains("存档")||l==detail.Split('\n')[0]))),detail,this,true)
        : MessageBox.Show(this, detail, title, MessageBoxButton.OKCancel, MessageBoxImage.Information, MessageBoxResult.Cancel) == MessageBoxResult.OK;
    void Save(Settings s) { Atomic(Prefs, s); prefs = s; }
    async Task Handle(Command c, string[]? drop = null)
    {
        if (health) { if (c.Action == "init") await Probe(); return; }
        if(c.Action is "report-end" or "report-clipboard"){if(smokeResult==null)ReportCommand(c);return;}
        if (c.Action=="diagnostic-export"){await ExportDiagnostics(c,drop);return;}
        if (c.Action is "owDrop" or "owAdd" or "owDir" or "owVehicle" &&
            (busy || writing || phase=="arming") && smokeResult==null)
        {
            var reason=refreshingMods?"正在刷新模组":"正在处理其他操作";
            Send(new{type="drop-rejected",message=reason+(c.Action=="owDrop"?"，请稍后再拖入":"，请稍后再添加")});
            return;
        }
        if(c.Action is "owRepairEnv" or "owUndoEnv" && (busy || writing || phase=="arming")){
            Send(new{type="drop-rejected",message="正在处理其他操作，请稍后检查环境"});
            return;
        }
        if (phase == "arming") return;
#if STATION_ISOLATED
        if(c.Action is "folder" or "start" or "settings" or "owCheck" or "owDelta" or "owDecals" or "owGithubFile" or "owGit" or "fixBuiltin" or "fixForce" or "fixOnline" or "fixOffline" or "fixInstall" or "fixUndo" or "fixRecover" or "hubOnline" or "owExport" or "feedback-open" or "feedback-copy" or "gc-link" or "owDrop" or "owVehicle" or "owAdd" or "owDir"){
            Send(new{type="error",message="这是离线隔离测试版，不切换目录、不联网、不启动游戏。"});return;
        }
        if(game!=null)Isolation.Check(game.Root);
#endif
        if (c.Action is "guide-export" or "guide-site")
        {
#if !STATION_ISOLATED && !CATALOG_TEST && !GROUND_LAB
            if (busy || writing || smokeResult != null || c.Value != null || c.Id != null || c.On) return;
            busy = true;
            try
            {
                if (c.Action == "guide-export") ExportCreatorKit();
                else
                {
                    const string manual = "https://github.com/cnlaosiji/OpenWT-GroundCrew-Community/blob/main/docs/README.md";
                    using var browser = Process.Start(new ProcessStartInfo(manual) { UseShellExecute = true });
                }
            }
            catch (Exception) { Send(new { type = "guide-error", message = c.Action == "guide-site" ? "无法打开系统浏览器" : "无法导出开发套件" }); }
            finally { busy = false; }
#else
            Send(new{type="guide-error",message="隔离版仅供离线阅读"});
#endif
            return;
        }
        if (c.Action.StartsWith("feedback-", StringComparison.Ordinal))
        {
            if (!busy || smokeResult != null) FeedbackCommand(c);
            return;
        }
        if (c.Action is "notice-read" or "resources-open" or "resources-copy" or "resources-refresh" or "gc-qq")
        {
            if (!health && smokeResult == null) DiscoveryAction(c);
            return;
        }
        if (c.Action.StartsWith("gc-mirror-", StringComparison.Ordinal)) { await MirrorAction(c);return; }
        if (c.Action.StartsWith("gc-", StringComparison.Ordinal)) { if (smokeResult == null) await ManageCrew(c); return; }
        if (c.Action.StartsWith("patch-",StringComparison.Ordinal)) { PatchReply(c);return; }
        if (c.Action == "answer" && prompt != null && c.Id == question) { prompt.TrySetResult(int.Parse(c.Value!)); return; }
        if (c.Action == "cancel") { if (!writing) cts?.Cancel(); return; }
        if (busy || smokeResult != null && c.Action != "init") return;
        if (c.Action is "folder" or "owDrop" or "hubR5" or "hubOffline" or "fixOnline" or "fixForce" or "fixOffline" or "fixUndo" or "fixInstall" or "fixRecover" or "fixBuiltin")
            CancelPatchDiscovery();
        busy = true; cts = new(); var token = cts.Token;
        string? message = null;
        bool replacingRoot = false;
        try
        {
            if (c.Action.StartsWith("author-", StringComparison.Ordinal) || c.Action.StartsWith("featured-", StringComparison.Ordinal))
            {
#if STATION_ISOLATED || CATALOG_TEST || GROUND_LAB
                Send(new{type="author-state",featured=c.Action.StartsWith("featured-",StringComparison.Ordinal),error="隔离测试版不访问外部仓库。"});
#else
                if (open != null && c.Action is "author-install" or "featured-install")
                {
                    var shelf = c.Action == "featured-install" ? community : authors;
                    message = await InstallFire(open, shelf.ResolveInstall(c), token);
                    if (IsLoaded) Display(message);
                }
                else if (open != null) await AuthorAction(c, token);
#endif
                return;
            }
            if (open != null && c.Action is not ("init" or "folder" or "rescan" or "settings"))
            {
                if(c.Action is "hubVisit" or "modsVisit")
                {
                    if (!waitingStart && state is { Running:false, Recovery:false })
                    {
                        refreshingMods=true;
                        try { await Visit(open,c.Action=="hubVisit"); }
                        finally { refreshingMods=false; }
                    }
                    return;
                }
                writing = c.Action is not ("start" or "hubR5" or "owGit" or "owGithubFile" or "fixForce" or "fixOnline" or "hubOnline" or "hubOffline" or "hubInstall" or "hubPatchInstall");
                try { message = await OpenAction(c, drop ?? [], token); } finally { writing = false; }
                if (IsLoaded) Display(message,c.Action);
                return;
            }
            switch (c.Action)
            {
                case "init":
                case "rescan":
                    Progress("读取版本与模组"); updates.Clear(); hints.Clear();
                    if (c.Action == "init") await InitialScan(); else await Scan();
                    if (smokeResult != null) { Display(); await Smoke(); return; }
                    if (state?.Running != true && prefs.CheckMods && mods.Any(m => m.Repo != null)) { Display(); await Check(true, token); }
                    break;
                case "folder":
                    var choose = new OpenFolderDialog { Title = "选择受信任的 OpenWT 或 WOP 游戏根目录" };
                    if (choose.ShowDialog(this) == true)
                    {
                        Require(OpenWt.Detect(choose.FolderName) || Game.Valid(choose.FolderName), "目录缺少离线启动入口或客户端文件");
                        if (OpenWt.Detect(choose.FolderName))
                        {
                            Require(!new Game(choose.FolderName).Pending, "请先处理 WOP 未完成的事务");
                            if (!Confirm("信任此 OpenWT 安装？", "启动器会调用所选目录内的 OpenWT 程序及模组管理脚本。\n" + choose.FolderName)) break;
                            _ = new OpenWt(new Game(choose.FolderName));
                        }
                        replacingRoot = true;
                        ClearSelection();
                        game = new Game(choose.FolderName);
                        await Scan();
                        _ = open?.Snapshot();
                        Save(prefs with { Folder = choose.FolderName });
                    }
                    break;
                case "settings":
                    var src = string.IsNullOrWhiteSpace(c.Value) ? "" : Feed.Repository(c.Value);
                    Save(prefs with { Source = src, CheckMods = c.On }); updates.Clear(); hints.Clear(); message = "设置已保存"; break;
                case "start":
                    Require(!waitingStart, "游戏正在启动");
                    (game ?? throw new IOException("请选择游戏目录")).Start(); waitingStart = true;
                    message = "已调用离线版入口"; break;
                case "toggle":
                    await Write(() => game!.Toggle(c.Id!, c.On)); message = "模组设置已保存，下次启动生效"; break;
                case "undo":
                    if (Confirm("恢复补丁文件", "将恢复上次更新前的文件。存档与模组保持不变。"))
                    {
                        await Write(game!.Rollback); message = "已恢复更新前的文件";
                    }
                    break;
                case "check":
                case "checkMods":
                    if (c.Action == "check") { updates.Remove("patch"); hints.Remove("patch"); }
                    else { foreach (var updateKey in updates.Keys.Where(k => k.StartsWith("mod:")).ToArray()) updates.Remove(updateKey); hints.Clear(); }
                    await Scan(); await Check(c.Action == "checkMods", token);
                    message = hints.GetValueOrDefault(c.Action == "check" ? "patch" : "mods") ?? "检查完成";
                    break;
                case "import":
                case "importMod":
                    var picker = new OpenFileDialog { Title = c.Action == "import" ? "选择本地增强补丁" : "选择模组包", Filter = "ZIP 压缩包|*.zip" };
                    if (picker.ShowDialog(this) == true) message = await Package(picker.FileName, c.Action == "import", null, null);
                    break;
                case "download":
                    string key = c.Id ?? "patch";
                    Require(updates.ContainsKey(key), "请重新检查更新");
                    Release r = updates[key];
                    bool patch = key == "patch";
                    if (!Confirm("从 GitHub 下载", r.Repo + "\n" + r.Asset + "  " + r.Tag + "\n\n确认信任该发布者后继续。下载完成将再次确认安装。")) break;
                    string file = Path.Combine(Home, Guid.NewGuid().ToString("N") + ".zip");
                    try
                    {
                        Progress("连接 GitHub", 0, true);
                        await Task.Run(() => Feed.Download(r, file, p => Progress("正在下载", p, true), token));
                        message = await Package(file, patch, patch ? null : key["mod:".Length..], r);
                    }
                    finally { if (File.Exists(file)) File.Delete(file); }
                    break;
                default: throw new IOException("未知操作");
            }
            Display(message);
        }
        catch (Exception e)
        {
            if (smokeResult == null && (c.Action == "init" || replacingRoot || (c.Action == "folder" && game == null)))
            {
                ClearSelection();
                Display();
                Failure(e);
                return;
            }
            if(open!=null && c.Action is ("start" or "owCheck") && e is not (LaunchProblem or OperationCanceledException or System.ComponentModel.Win32Exception {NativeErrorCode:1223}) && open.Recent!=null)
                e=new LaunchProblem(open.Recent.Failed(e));
            if (open != null || c.Action is "import" or "download" or "importMod" or "undo" or "toggle")
            {
                try { if (!c.Action.StartsWith("hq", StringComparison.Ordinal)&& !c.Action.StartsWith("quick-",StringComparison.Ordinal)) await Scan(); Display(); }
                catch when (open != null && c.Action == "start")
                {
                    // Even if the exit rescan fails, replace the in-flight controls.
                    try { state = open.Info(); Display(); } catch { }
                }
                catch { }
            }
            Failure(e);
        }
        finally { busy = false; cts.Dispose(); cts = null; if (c.Action == "init" && IsLoaded) BeginCheck(); }
    }
    async Task Watch()
    {
        int misses = 0;
        while (IsLoaded)
        {
            await Task.Delay(3500);
            if (!IsLoaded || busy || game == null || state == null) continue;
            bool running = open?.OfficialBusy ?? game.Running();
            if (waitingStart && !running && ++misses < 3) continue;
            if (!waitingStart && state.Running == running)
            {
                if (open != null && (state.Recovery != open.Blocked || running && externalClient != OpenLaunch.ClientActive(open.Root))) { state = open.Info(); Display(); }
                continue;
            }
            misses = 0;
            waitingStart = false;
            state = state with { Running = running };
            if (open != null && !running) { await Handle(new("rescan")); continue; }
            Display();
        }
    }
    async Task Write(Action action)
    {
        writing = true;
        try { Progress("正在写入并校验文件"); await Task.Run(action); updates.Clear(); hints.Clear(); await Scan(); }
        finally { writing = false; }
    }
    async Task<string?> Package(string file, bool patch, string? id, Release? remote)
    {
        var g = game ?? throw new IOException("未选择游戏目录"); Progress("核对安装包与本地版本");
        string digest = await Task.Run(() => Hash(file));
        Require(remote == null || digest == remote.Digest, "安装包校验失败");
        if (patch)
        {
            var p = await Task.Run(() => g.Review(file));
            Require(remote == null || remote.Version == p.Version, "补丁版本与 Release 不一致");
            if (!Confirm("确认安装增强补丁", $"WOP {p.BaseVersion} → 增强补丁 v{p.Version}\n将备份并替换 {p.Files.Length} 个文件\n{string.Join("\n", p.Files.Take(10).Select(x => x.Path))}\n\n补丁可更改游戏程序，请确认来源可信。\nSHA-256  {digest}")) return null;
            await Write(() => g.Install(file, digest, n => Progress("安装增强补丁", n)));
        }
        else
        {
            var m = await Task.Run(() => g.ReviewMod(file, id, remote?.Version));
            var old = mods.FirstOrDefault(x => x.Id == m.Id);
            if (!Confirm("确认安装模组", $"{m.Name}   v{m.Version}\nID  {m.Id}\n作者  {m.Author}\n来源  {m.Repo ?? "本地导入"}\n\n" + (old != null ? "旧包将备份，原目录形式将转换为 ZIP。" : "安装到 Mod 目录，下次启动生效。"))) return null;
            await Write(() => g.InstallMod(file, digest, id, remote?.Version));
        }
        return "已安装并复核";
    }
    async Task Check(bool mod, CancellationToken token)
    {
        if (!mod)
        {
            Require(!string.IsNullOrWhiteSpace(prefs.Source), "请在设置中填写公开补丁仓库，或直接导入本地 ZIP");
            Require(state?.BaseVersion is "0.9.5+" or "0.9.5", "无法识别基础版本");
            Progress("检查 GitHub 正式版", -1, true);
            var r = await Feed.Latest(prefs.Source, state!.BaseVersion == "0.9.5+" ? "patch_from_095plus.zip" : "patch_from_095.zip", token);
            if (state.Patch.StartsWith('v') && Version.Parse(state.Patch[1..]) >= Version.Parse(r.Version)) hints["patch"] = "已是最新版本";
            else { updates["patch"] = r; hints["patch"] = "发现增强补丁 " + r.Tag; }
            return;
        }
        var list = mods.Where(m => m.Repo != null && m.Error == null && !m.Builtin && (open == null || (!PairBridge.Protected(m.Id) && !open.Center.Locked(m.Id) && !open.Center.IsPatch(m.Id)))).ToArray();
        int errors = 0;
        foreach (var m in list)
        {
            token.ThrowIfCancellationRequested(); Progress("检查模组更新 · " + m.Id, -1, true);
            try
            {
                Require(IsVersion(m.Version), "本地版本不符合三段格式");
                var r = await Feed.Latest(m.Repo!, m.Id + ".zip", token);
                if (Version.Parse(r.Version) > Version.Parse(m.Version)) updates["mod:" + m.Id] = r;
                else hints["mod:" + m.Id] = "已是最新版本";
            }
            catch (Exception e) when (!token.IsCancellationRequested) { hints["mod:" + m.Id] = e.Message; errors++; }
        }
        hints["mods"] = list.Length == 0 ? "没有配置 GitHub 的第三方模组" : $"已检查 {list.Length} 个模组，可更新 {updates.Keys.Count(x => x.StartsWith("mod:"))} 个，失败 {errors} 个";
    }
    async Task Capture(string section)
    {
        using var file = File.Open(smokeResult + "." + section + ".png", FileMode.CreateNew);
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }
    async Task Smoke()
    {
        await Task.Delay(500);
#if STATION_ISOLATED
        if(open!=null)await open.Hq.Scan(open,(s,n)=>Progress(s,n));
#elif CATALOG_TEST
        if(open!=null && File.Exists(open.At("feedback.fixture")))await FeedbackSmoke(open);
        else if(open!=null)await MarketSmoke(open);
#endif
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=crew]').click()");
        await Task.Delay(320); await Capture("crew");
#if GROUND_LAB
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"mock","latest.json"))){
            busy=false;
            await ManageCrew(new Command("gc-check"));
            await Task.Delay(350);await Capture("release");
            crewPrefs=new("stable",true,false);
            await AutoCrew();
            Require(phase=="available" && temp==null,"自动下载默认关闭检查失败");
            crewPrefs=new("stable",true,true);
            await AutoCrew();
            Require(phase=="ready","自动下载未就绪");
            await Task.Delay(350);await Capture("ready");
            await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=gc-ask]').click()");
            await Task.Delay(220);await Capture("exit");
            busy=true;
        }
#endif
        await web.CoreWebView2.ExecuteScriptAsync("dlg.close()");
        await Capture("patch"); var doc = await web.CoreWebView2.ExecuteScriptAsync("document.body.innerText.slice(0,400)");
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=mods]').click()");
        await Task.Delay(450);
        await Capture("mods"); var view = await web.CoreWebView2.ExecuteScriptAsync("document.body.innerText.slice(0,500)");
        if (open != null)
        {
            foreach (var section in new[] { "gameSettings", "play", "queue", "update" })
            {
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=" + section + "]').click()");
                await Task.Delay(280); await Capture(section);
            }
        }
#if DEBUG
        if (open != null && File.Exists(open.At("standalone-preview.fixture")))
            await SmokeStandalone(open);
#endif
        Atomic(smokeResult!, new { state, openSettings = open?.Settings, mods = mods.Select(m => new { m.Id, m.Version, m.Author }), patchView = Parse<string>(doc), modView = Parse<string>(view) });
        Close();
    }
}
