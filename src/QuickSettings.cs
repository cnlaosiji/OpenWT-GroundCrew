// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Only this service owns the two write commands. Slot requests still use the read-only station.py.
sealed class QuickSettings
{
    const string RuntimeHash = "3adbbf2af609e206e3ca18cd55fc7c4b52f5c8bb8218dd99fd5a9e50d7a193cd";
    JsonObject? status;
    string? failure;
    public bool? State(string key) => status?[key]?["on"]?.GetValue<bool>();
    public string Error(string key) => failure ?? status?[key].Str("error") ?? "";
    public bool Paired => status?["notice"].Flag("paired") == true;
    static async Task<JsonObject> Call(OpenWt ctx, JsonObject command)
    {
        Require(ctx.Manifest.Str("buildId") == Standalone.Target, "该构建未适配快捷设置");
        ctx.Available();
        bool trial=TrialAi.Current(ctx);
        if(trial){ TrialAi.VerifyCurrent(ctx); await ctx.Fixes.RequireTrialBase(ctx); }
        else if(command.Str("op")!="state")ExistingPair.RequireMutable(ctx);
        string py = ctx.At("runtime/python/python.exe");
        using var held = File.Open(py, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(Convert.ToHexStringLower(SHA256.HashData(held)) == RuntimeHash, "OpenWT 运行环境已更改");
        var start = new ProcessStartInfo(py)
        {
            WorkingDirectory = ctx.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var bundle = new QuickBundle(trial || command.Str("op")=="logo"?new():await Fixes.VerifiedOverlay(ctx),trial,trial && LocalR5.Current(ctx));
        foreach (string arg in new[] { "-I", "-B", "-X", "utf8", bundle.Script }) start.ArgumentList.Add(arg);
        ctx.Available();
        using var process = Process.Start(start) ?? throw new IOException("无法启动快捷设置工具");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        await process.StandardInput.WriteAsync(command.ToJsonString()); process.StandardInput.Close();
        await process.WaitForExitAsync(); await error;
        var raw = await output;
        Require(raw.Length > 0, "快捷设置未返回结果，请重新扫描");
        var report = Parse<JsonObject>(raw);
        Require(process.ExitCode == 0 && report.Flag("ok"), report.Str("error"));
        return report;
    }
    sealed class QuickBundle : IDisposable
    {
        readonly PrivateStage stage = new();
        readonly List<FileStream> locks = new();
        public string Script => stage.PathFor("quick.py");
        public QuickBundle(Dictionary<string,string> verified,bool trial,bool local)
        {
            try {
                if (trial) TrialAi.Stage(stage,locks,local);
                else foreach (string name in new[]{"quick.py","pair.py","layout.py","bridge.py","pins.json"}) {
                    using var src = typeof(QuickSettings).Assembly.GetManifestResourceStream(name=="quick.py"?name:"pair."+name)
                        ?? throw new IOException("缺少快捷设置组件");
                    var f = File.Open(stage.PathFor(name),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read);
                    locks.Add(f);Fixes.StageHelper(name,src,f,verified);f.Flush(true);
                }
            } catch {Dispose();throw;}
        }
        public void Dispose(){foreach(var f in locks)f.Dispose();stage.Dispose();}
    }
    public async Task Read(OpenWt ctx)
    {
        status = null; failure = null;
        if (ctx.Manifest.Str("buildId") != Standalone.Target) return;
        try {
            if(ExistingPair.Present(ctx) && !TrialAi.Current(ctx)){
                var notice=ctx.Library.Rows("mods").FirstOrDefault(m=>m.Str("id")==Station.NoticeId && !m.Flag("missing"));
                if(ctx.Library.Flag("ok")) status=new JsonObject{["notice"]=new JsonObject{["on"]=notice.Flag("active"),["paired"]=true}};
                failure=ExistingPair.Message;
                return;
            }
            status = await Call(ctx, new() { ["op"] = "state" });
        }
        catch (Exception ex) { failure = ex.Message; }
    }
    public async Task<string> Toggle(OpenWt ctx, string op, bool on, Func<string, string, string[], Task<int>> ask)
    {
        Require(op is "logo" or "notice", "未知快捷设置");
        ctx.Available();
        if(TrialAi.Current(ctx)) TrialAi.VerifyCurrent(ctx); else ExistingPair.RequireMutable(ctx);
        if (op=="notice") await Read(ctx);
        var current = State(op);
        Require(current.HasValue, Error(op) is { Length: > 0 } detail ? detail : "请先重新扫描快捷设置");
        Require(current != on, "设置已变化，请重新扫描");
        string token = status?[op].Str("token") ?? "";
        Require(Sha(token), "请重新扫描");
        if (op == "notice" && Paired)
        {
            var pair = await PairBridge.Run(ctx, "status");
            Require(pair.Flag("ok") && pair.Flag("paired") && pair.Flag("canRollback"), "模组与火控安装记录不符。未做更改，AI 火控保持原状态。");
        }
        var title = op == "logo" ? "跳过蜗牛片头" : "关闭低清提示";
        var body = op == "logo" ? (on ? "将片头视频改名保留，下次启动时跳过。" : "恢复原视频文件名，下次启动时播放。") :
            (on ? (File.Exists(ctx.At("Mod/" + Station.NoticeId + ".zip")) ? "" : "首次使用会添加提示模组。\n") +
                "仅隐藏提示文字，不改变画质或 AI 火控。" : "恢复低清提示，保留画质和 AI 火控设置。");
        if (await ask(title, body, [op=="notice" ? (on ? "隐藏提示" : "恢复提示") : (on ? "确认开启" : "确认关闭")]) != 0) return "";
        ctx.Available();
        try
        {
            var report = await Call(ctx, new() { ["op"] = op, ["on"] = on, ["token"] = token });
            Require(report["on"]?.GetValue<bool>() == on, "操作结果不符，请刷新");
        }
        finally { await Read(ctx); }
        Require(State(op) == on, "无法确认最新状态，请重新扫描");
        return title + (on ? "已开启" : "已关闭") + " · 下次启动生效";
    }
}

sealed partial class Shell
{
    async Task<string?> QuickAction(OpenWt ctx, Command command)
    {
        Require(command.Id == null && command.Value == null && command.Action is "quick-logo" or "quick-notice", "无效的快捷设置请求");
        var op = command.Action[6..];
        async Task<int> ConfirmSwitch(string title, string text, string[] buttons)
        {
            int choice = await Ask(title, text, buttons);
            if (choice == 0) Progress(op == "logo" ? "校验片头视频" : "正在更新提示设置");
            return choice;
        }
        try { return await ctx.Quick.Toggle(ctx, op, command.On, ConfirmSwitch); }
        finally
        {
            if (op == "notice" && !ctx.OfficialBusy && !ctx.Blocked) await ScanOpen(game!, false);
            state = ctx.Info();
        }
    }
}
