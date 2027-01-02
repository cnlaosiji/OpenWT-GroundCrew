namespace Wop;

using static SignedIndex;

sealed record ModRule(string Pin = "", string Skip = "");
sealed record NativeBackup(string Id, string Build, string Installed, string? Previous, bool Enabled, string Version);
sealed class CatalogCenter(Game game)
{
    public const string PatchTitle="地勤站 · 游戏版本补丁";
    public CatalogSource Source { get; } = new(Path.Combine(CrewUpdate.Home,"verified-"+Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(game.Root.ToUpperInvariant())))[..20]+".json"));
    public void CheckPreset(OpenWt ctx,string name){
        var local=ctx.Library.Rows("mods").Where(m=>(FirstTest.Protected(m.Str("id"))||IsPatch(m.Str("id")))&&!m.Flag("missing")).ToArray();
        if(local.Length==0)return;
        var saved=name is "all" or "vanilla" ? null: Parse<JsonObject>(TextFile(ctx.At("Mod/config.json")))["presets"]?[name]?["enabled"]?.AsArray();
        foreach(var m in local){
            bool desired=name=="all" || (saved?.Any(n=>n?.ToString()==m.Str("id"))??false);
            if(FirstTest.Protected(m.Str("id")))Require(desired==m.Flag("enabled"),FirstTest.ReadOnly);
            Require(desired==m.Flag("enabled"),"此预设会改变游戏版本补丁的开关。请先在版本补丁分区单独调整。");
        }
    }
    public bool IsPatch(string id)=>Source.PatchLabels.Any(item=>item.Id==id);
    static string PatchNotice(Offer m)=>PatchTitle+"\n"+m.Name+"　补丁 v"+m.Version+"\n适用构建　"+m.BuildId+"\n社区维护，非上游官方升级。本体版本不变，不自动安装。\n\n修复说明\n"+(m.Notes==""?m.Description:m.Notes)+"\n\n";
    public async Task<string> SwitchPatch(OpenWt ctx,string id,Func<string,string,string[],Task<int>> ask){
        var item=Source.PatchLabels.Single(m=>m.Id==id);
        var local=Installed(ctx,id);
        Require(local!=null && !local.Flag("readOnly") && !local.Flag("builtin"),"未识别到可操作的补丁");
        Build(ctx);
        bool disable=local.Flag("enabled");
        Require(disable || item.BuildId==ctx.Manifest.Str("buildId"),"此补丁不适用于当前构建");
        var title=disable?"停用版本补丁":"启用版本补丁";
        return await ctx.Change(disable?"disable":"enable",[id],(_,d,b)=>ask(title,PatchTitle+"\n本地补丁 v"+local.Str("version")+"　"+item.Name+"\n本体版本不变。\n"+d,b),true);
    }
    readonly string prefs = Path.Combine(CrewUpdate.Home, "catalog-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(game.Root.ToUpperInvariant())))[..20] + ".json");
    Dictionary<string, ModRule>? rules;
    Dictionary<string, ModRule> Rules
    {
        get
        {
            if (rules != null) return rules;
            try { rules = File.Exists(prefs) ? Parse<Dictionary<string, ModRule>>(TextFile(prefs)) : new(); }
            catch { Last = "版本偏好文件损坏，已停止更新，请核对 " + prefs; rules = new(); rulesError = true; }
            return rules;
        }
    }
    bool rulesError;
    public JsonObject? Pair { get; private set; }
    public string Last { get; private set; } = "";
    const string Store = ".wop-launcher/catalog/";
    string Receipt(string id)
    {
        Require(ValidId(id) && id != Fire, "无效的原生备份 ID");
        return game.At(Store + id + ".json");
    }
    public bool Locked(string id) => !string.IsNullOrEmpty(Rules.GetValueOrDefault(id)?.Pin) || rulesError;
    public void SetRule(OpenWt ctx, string id, string op)
    {
        Require(ValidId(id), "不支持此 ID");
        var changed = new Dictionary<string, ModRule>(Rules); Require(!rulesError, "请先修复版本偏好");
        var r = changed.GetValueOrDefault(id) ?? new();
        if (op == "pin")
        {
            var installed = Installed(ctx, id).Str("version");
            Require(r.Pin != "" || ValidVer(installed), "没有可锁定的已安装版本");
            changed[id] = r with { Pin = r.Pin == "" ? installed : "" };
        }
        else
        {
            var v = Source.Index?.Mods.Single(m => m.Id == id).Version ?? throw new IOException("需先读取签名目录");
            changed[id] = r with { Skip = r.Skip == v ? "" : v };
        }
        Atomic(prefs, changed); rules = changed;
    }
    static JsonObject? Installed(OpenWt ctx, string id) => ctx.Library.Rows("mods").FirstOrDefault(m => m.Str("id") == id && !m.Flag("missing"));
    public async Task Diagnose(OpenWt ctx)
    {
        ctx.Available();
        await ctx.Refresh();
        await ReadPair(ctx);
    }
    public void ClearPair() => Pair=null;
    internal static bool HistoryUndo(JsonObject? r) => r!=null && PairBridge.AllowsLaunch(r) &&
        r.Str("version")==TrialAi.Version && r.Str("launchProof")=="emptyReplay" &&
        !r.Flag("canRollback") && r.Flag("historyRollback") && r.Flag("active") && r.Flag("enabled");
    public async Task ReadPair(OpenWt ctx)
    {
        Pair = null;
        if (ctx.Manifest.Str("buildId") != Standalone.Target) return;
        try
        {
            Pair = await PairBridge.Run(ctx,"status");
            if (Pair.Str("version")==TrialAi.Version && Pair.Flag("paired") && !Pair.Flag("canRollback"))
            {
                Pair["message"]=HistoryUndo(Pair) ? "已核实卸载记录，可启动或回退陆战 AI。" : PairBridge.AllowsLaunch(Pair)
                    ? "模组组合已变化。AI 检查通过，可以启动，暂不能回退。"
                    : "AI 配套待核对，暂不能回退。请点「环境检查」查看原因。";
            }
            if (Pair.Flag("ok") && Pair.Flag("paired") && Pair.Flag("canRollback") && (Pair.Str("version") is TrialAi.Version or LocalR5.Version))
            {
                try { Pair["controls"]=(await TrialAi.Settings(ctx)).DeepClone(); }
                catch(Exception e){ Pair["controlsError"]=e.Message; }
            }
        }
        catch (Exception ex) { Pair = new JsonObject { ["state"] = "error", ["message"] = ex.Message }; }
    }
    internal static string Condition(OpenWt ctx, Offer m, JsonObject? local, JsonObject? pair, ModRule rule)
    {
        if (ctx.Manifest.Str("buildId") != m.BuildId) return "构建不匹配";
        if(m.Id==Fire && pair.Str("state")=="protected" && !(TrialAi.Supports(m) && TrialAi.Prior(pair.Str("version")))) return "只读";
        if (m.Id == Fire && !PairBridge.Supports(m)) return "需适配新版地勤站";
        if (rule.Pin != "") return "已锁定";
        if (rule.Skip == m.Version) return "已忽略";
        if (local.Flag("builtin") || local.Flag("readOnly") || FirstTest.Protected(local.Str("id"))) return "只读";
        if (m.Id == Fire && pair != null && !pair.Flag("ok")) return "需诊断";
        if (local == null) return "可安装";
        var v = local.Str("version");
        if (!ValidVer(v)) return "版本未知";
        if (v == m.Version && m.Id == Fire && pair?.Str("state") == "missing_adapter") return "补齐配套";
        int diff = new Version(v).CompareTo(new Version(m.Version));
        return diff < 0 ? "可更新" : diff == 0 ? "已是最新" : "本地较新";
    }
    public object View(OpenWt ctx)
    {
        var offers = Source.Index?.Mods ?? [];
        var local = ctx.Library.Rows("mods").Where(x => x.Str("id") != "" && !x.Flag("missing")).ToArray();
        var ids = offers.Select(x => x.Id).Concat(local.Select(m => m.Str("id"))).Distinct().ToList();
        if (Pair != null && (Pair.Flag("installed") || !Pair.Flag("ok") || Pair.Str("state") == "missing_mod") && !ids.Contains(Fire)) ids.Add(Fire);
        var rows = ids.Select(id =>
        {
            var m = offers.FirstOrDefault(x => x.Id == id)??Source.PatchLabels.FirstOrDefault(x=>x.Id==id);
            bool patch=m?.VersionPatch==true;
            var l = Installed(ctx, id);
            var fc = id == Fire;
            var status = fc ? Pair : null;
            var rule = Rules.GetValueOrDefault(id) ?? new();
            var state = m == null ? "仅本地" : Source.Index==null?"待检查":!ctx.Library.Flag("ok")?"待诊断":Condition(ctx, m, l, status, rule);
            if(patch && (l.Str("error")!="" || local.Count(x=>x.Str("id")==id)>1))state="需诊断";
            if (fc && status.Str("state")=="protected")state="只读";
            if (fc && status!=null && !status.Flag("ok"))state="需诊断";
            var active = fc ? status?["active"] : l?["active"];
            return new
            {
                id, patch,compatible=m?.BuildId==ctx.Manifest.Str("buildId"),
                patchToggle=patch && l!=null && !l.Flag("builtin")&&!l.Flag("readOnly") && state!="需诊断",
                name = m?.Name ?? (l.Str("name") != "" ? l.Str("name") : id),
                kind = m?.Kind ?? (fc ? "paired" : "native"),
                author = m?.Author is { Length: > 0 } ? m.Author : l.Str("author"),
                category = m?.Category is { Length: > 0 } ? m.Category : l.Str("category"),
                description = m?.Description is { Length: > 0 } ? m.Description : l.Str("description"),
                installed = l != null || status.Flag("installed"),
                version = l.Str("version") != "" ? l.Str("version") : status.Str("version"),
                enabled = status != null ? status["enabled"] : l?["enabled"],
                active,
                state,
                rule,
                diagnostic = status?.Str("message") ?? l.Str("error"),
                alert = l.Str("error") != "" || (status != null && (!status.Flag("ok") || status.Str("state") is "missing_adapter" or "missing_mod" or "conflict" or "missing_receipt")),
                waiting = l?["waitingFor"],
                conflicts = l?["conflictWith"],
                dependencies = m?.Dependencies ?? (l?["dependencies"] as JsonArray)?.Select(n => n?.ToString() ?? "").ToArray() ?? [],
                latest = Source.Index==null ? null:m?.Version,
                notes = m?.Notes,
                build = m?.BuildId,
                bytes = m?.Assets().Sum(a => a.Size) ?? 0,
                canUndo = fc ? status.Flag("canRollback") || HistoryUndo(status) : l != null && ValidId(id) && File.Exists(Receipt(id)),
                canInstall = state is "可安装" or "可更新" or "补齐配套"
            };
        }).ToArray();
        var patchUpdates=rows.Count(x=>x.patch && x.installed && x.compatible && x.state=="可更新");
        return new { patchUpdates,bound = CatalogSource.Bound, Source.CheckedAt, Source.CheckState, Source.Status, offline = Source.Folder != null, schema = Source.Index?.Schema, rows, Pair, Last };
    }
    void Build(OpenWt ctx)
    {
        var client = Parse<JsonObject>(TextFile(ctx.At("manifests/client.json")));
        var published = Parse<JsonObject>(TextFile(ctx.At("manifests/published.json")));
        Require(published.Str("buildId") == client.Str("buildId") && client.Str("buildId") == ctx.Manifest.Str("buildId"), "本体构建发生变化，请刷新");
        ctx.Available();
    }
    internal void Dependencies(OpenWt ctx, Offer[] batch, Dictionary<string, string[]> deps)
    {
        var seen = new HashSet<string>(); var stack = new HashSet<string>();
        void Visit(string id)
        {
            if (!deps.ContainsKey(id)) { Require(Installed(ctx, id).Flag("active"), "缺少生效的依赖 " + id + "，请一并选择或先启用"); return; }
            if (seen.Contains(id)) return;
            Require(stack.Add(id), "检测到循环依赖 " + id);
            foreach (var dep in deps[id])
            {
                if (id != Fire && dep == Fire) Require(Pair.Flag("active"), "请先完成火控配套，然后安装依赖它的模组");
                Visit(dep);
            }
            stack.Remove(id); seen.Add(id);
        }
        foreach (var item in batch) Visit(item.Id);
    }
    static string PlanText(JsonObject plan)
    {
        string changes = string.Join("\n", (plan["changed"] as JsonArray ?? []).Select(n => n?.ToString()));
        return "基线　" + plan.Str("baseline") + "\n模组与核心适配器　" + plan.Str("version") + "\n" + changes;
    }
    public async Task<string> Install(OpenWt ctx, string[] selected, Func<string, string, string[], Task<int>> ask,
        Action<string, int> progress, Action commit, CancellationToken ct, bool patchOnly=false, FireInstall? fire=null)
    {
        Last = "";
        Require(selected.Length is > 0 and <= 128 && selected.Distinct().Count() == selected.Length, "请选择不同的目录条目");
        if (fire == null) Source.Recheck();
        else { Require(!patchOnly && selected is [Fire], "请单独安装受支持的陆战 AI。"); fire.Guard(ctx); }
        Offer[] selection = fire == null ? selected.Select(id=>Source.Index!.Mods.Single(m=>m.Id==id)).ToArray() : [fire.Recheck()];
        Require(patchOnly ? selection.Length==1&&selection[0].VersionPatch : selection.All(m=>!m.VersionPatch),"版本补丁请单独预览，不能与普通模组批量安装。");
        progress("检查游戏构建与模组状态", 0);
        await Diagnose(ctx); Build(ctx);
        Require(ctx.Library.Flag("ok"), "原生模组库不可用 " + ctx.Notice);
        var batch=selection;
        foreach (var m in batch)
        {
            if(patchOnly)Require(Installed(ctx,m.Id).Str("error")=="" && ctx.Library.Rows("mods").Count(x=>x.Str("id")==m.Id&&!x.Flag("missing"))<=1,"补丁状态异常，请先诊断");
            var state = Condition(ctx, m, Installed(ctx, m.Id), Pair, Rules.GetValueOrDefault(m.Id) ?? new());
            Require(!rulesError, "无法安全读取版本锁定记录");
            Require(state is "可安装" or "可更新" or "补齐配套", m.Id + " · " + state + "，已停止安装");
        }
        var trial = batch.SingleOrDefault(TrialAi.Supports);
        if (trial!=null)
        {
            Require(batch.Length==1, "请单独安装陆战 AI 测试版。");
            await ctx.Fixes.RequireTrialBase(ctx);
        }
        var native = batch.Where(m => m.Kind == "native").ToArray();
        var pair = batch.SingleOrDefault(x => x.Kind == "paired");
        using var stage = new PrivateStage();
        if (fire == null) await Source.Copy(batch, stage, progress, ct);
        else await fire.Copy(stage, progress, ct);
        var deps = batch.ToDictionary(m => m.Id, m => SignedIndex.Inspect(stage.PathFor(m.Mod.File), m));
        Dependencies(ctx, batch, deps);
        using var bundle = new PrivateStage();
        if (pair != null)
        {
            foreach (var a in pair.Assets()) File.Move(stage.PathFor(a.File), bundle.PathFor(a.File));
            if (trial==null) Atomic(bundle.PathFor("artifacts.json"), new { schema = 1, pair.Id, pair.Version, pair.BuildId, mod = pair.Mod.File, adapter = pair.Adapter!.File });
        }
        void Validate()
        {
            ct.ThrowIfCancellationRequested();
            Build(ctx);
            if (fire == null) Source.Recheck();
            else { fire.Recheck(); fire.Guard(ctx); }
            foreach (var item in batch) foreach (var asset in item.Assets())
                SignedIndex.VerifyFile((item.Id == Fire ? bundle : stage).PathFor(asset.File), asset);
        }
        progress(fire == null ? "预检原生依赖、资源冲突和配套适配器" : "检查陆战 AI 兼容性", -1);
        var plan = pair == null ? null : await PairBridge.Run(ctx, "preflight", bundle.Root,trialOffer:trial);
        var text = new StringBuilder(patchOnly ? PatchNotice(batch[0]):"目标构建　" + ctx.Manifest.Str("buildId") + "\n");
        foreach (var m in batch)
        {
            text.AppendLine(m.Name + "　" + (Installed(ctx, m.Id)?.Str("version") ?? "未安装") + " → " + m.Version);
            if (deps[m.Id].Length > 0) text.AppendLine("依赖　" + string.Join("、", deps[m.Id]));
        }
        if (plan != null) text.AppendLine("\n" + PlanText(plan));
        if (native.Length > 0)
        {
            var targets = await NativeTargets(ctx, native.Select(m => m.Id).ToArray(), stage, text);
            var p = await NativePlan(ctx, "install", targets);
            text.AppendLine("\n原生预览　" + OpenWt.Summary(p));
            text.AppendLine(patchOnly?"确认后备份并启用此补丁，下一次启动时生效。":"原生管理器会启用所选普通模组。备份旧 ZIP 后应用。");
            if (pair != null) text.AppendLine("分两步提交。先安装普通模组，再重新预检并确认火控。后一步取消或失败会保留第一步，可逐项回退。");
            ct.ThrowIfCancellationRequested();
            if (await ask(patchOnly?"游戏版本补丁 · 安装预览":"批量安装预览", text.ToString(), [patchOnly?"确认安装补丁":pair == null ? "确认安装" : "先安装普通模组"]) != 0) return "已取消，未安装";
            commit(); Validate();
            var backups = native.Select(m => PrepareBackup(ctx, m)).ToArray();
            progress("原生管理器正在提交", -1);
            await ctx.Tool(OpenWt.ModTool, ["apply", "install", .. targets, "--token", p.Str("token")]);
            foreach (var entry in backups) Atomic(Receipt(entry.Id), entry);
            Last = patchOnly?"已安装游戏版本补丁 v"+batch[0].Version+"，本体版本不变。":"原生管理器已提交 " + native.Length + " 项，可逐项回退。";
            if (pair != null)
            {
                await ctx.Refresh();
                plan = await PairBridge.Run(ctx, "preflight", bundle.Root,trialOffer:trial);
                text = new StringBuilder(Last + "\n\n" + PlanText(plan));
            }
        }
        if (pair != null)
        {
            ct.ThrowIfCancellationRequested();
            if (fire != null)
            {
                if (!fire.Direct && await ask("安装陆战 AI", (fire.Trial?"松山猫 · 陆战 AI v2.1.3 测试版（仅普通陆历）":"松山猫 · 陆战 AI 火控调优 v1.3.1")+"\n签名和兼容性检查通过。安装时会备份原文件，保留已有开关。", [fire.Trial?"安装测试版":"安装"]) != 0) return "已取消，未安装";
            }
            else if (await ask(patchOnly?"游戏版本补丁 · 配套预览":"确认配套安装", text + "\n\n将同时安装原生包和核心适配器，保留已有开关。", ["备份并安装双包"]) != 0) return Last + " 已取消火控安装";
            commit(); Validate(); progress(fire == null ? "提交火控配套并校验备份" : "备份并安装陆战 AI", -1);
            var result = await PairBridge.Run(ctx, "install", bundle.Root, plan!.Str("token"),trial);
            Last += fire == null ? " 火控配套已安装。" + result.Str("backup") : "陆战 AI v"+pair.Version+" 已安装，可在下载中心回退。";
        }
        return Last;
    }
    internal static async Task<string[]> NativeTargets(OpenWt ctx, string[] ids, PrivateStage stage, StringBuilder? preview = null)
    {
        var response = await ctx.Tool(OpenWt.ModTool, ["sniff", .. ids.Select(id => stage.PathFor(id + ".zip"))]);
        var rows = response.Rows("items").ToArray();
        Require(rows.Length == ids.Length, "原生识别结果数量不符");
        return ids.Select(id =>
        {
            var row = rows.Single(m => m.Str("id") == id);
            string target = row.Str("target");
            if (row["warnings"] is JsonArray { Count: > 0 } warnings) preview?.AppendLine("兼容提示　" + id + "　" + string.Join("、", warnings.Select(x => x?.ToString())));
            Require(row.Str("scope") == "normal" && row.Str("error") == "" && target.StartsWith(stage.PathFor(id + ".zip") + "|" + id + "|", StringComparison.Ordinal),
                "仅支持原生普通模组 " + id + " " + row.Str("error"));
            return target;
        }).ToArray();
    }
    internal static async Task<JsonObject> NativePlan(OpenWt ctx, string action, string[] targets)
    {
        var plan = await ctx.Tool(OpenWt.ModTool, ["preview", action, .. targets], true);
        var conflicts = plan.Rows("conflicts").Where(x => x.Str("winner") == "").Select(x => x.Str("key")).ToArray();
        Require(plan.Flag("ok") && Sha(plan.Str("token")) && conflicts.Length == 0, "预检未通过，请先处理冲突 " + string.Join("、", conflicts) + " " + plan.Str("error"));
        Require(plan["waiting"] is not JsonArray { Count: > 0 }, "存在等待依赖的模组 " + plan["waiting"]);
        Require(plan["removed"] is not JsonArray removed || removed.All(x => (action == "uninstall" || action == "disable") && targets.Contains(x?.ToString())), "操作会停用其他模组，已阻止");
        return plan;
    }
    NativeBackup PrepareBackup(OpenWt ctx, Offer m)
    {
        var local = Installed(ctx, m.Id);
        string? previous = null;
        if (local != null)
        {
            Require(local.Str("source") == m.Mod.File && local.Str("scope") == "normal", "请先处理非标准目录或同名模组 " + m.Id);
            var path = ctx.At("Mod/" + m.Mod.File);
            previous = Hash(path);
            var copy = ctx.At(Store + previous + ".zip");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            if (!File.Exists(copy)) File.Copy(path, copy);
            Require(Hash(copy) == previous, "原版备份校验失败");
        }
        return new(m.Id, m.BuildId, m.Mod.Sha256, previous, local.Flag("enabled"), local.Str("version"));
    }
    public async Task<string> Undo(OpenWt ctx, string id, Func<string, string, string[], Task<int>> ask)
    {
        Require(!Locked(id), "请先解除版本锁定");
        Build(ctx);
        if (id == Fire)
        {
            var plan = await PairBridge.Run(ctx, "preview-rollback");
            bool local=plan.Str("version")==LocalR5.Version;
            bool empty=plan.Flag("historyRollback");
            var pairText=local ? (plan.Flag("installed")?"撤回 2.3.0 R5，恢复原有陆战 AI。":"卸载 2.3.0 R5，恢复安装前的文件。")+"保留低清提示设置。\n"+PlanText(plan) : empty ? "将卸载陆战 AI 2.1.3 并恢复安装前的文件。先备份当前登记和回执。不会重装已卸载的模组。\n"+PlanText(plan) :
                PlanText(plan)+"\n恢复安装前的火控版本，保留低清提示设置。";
            if (await ask(local?"撤回陆战 AI 测试版":empty?"回退并卸载陆战 AI":IsPatch(id)?"游戏版本补丁 · 配套回退":"火控配套回退", pairText, ["确认回退"]) != 0) return "已取消回退";
            await PairBridge.Run(ctx, "rollback", null, plan.Str("token"));
            return Last = "已恢复配套安装前的文件";
        }
        var receipt = Receipt(id);
        var b = Parse<NativeBackup>(TextFile(receipt, 8192));
        var current = ctx.At("Mod/" + id + ".zip");
        Require(b.Id == id && b.Build == ctx.Manifest.Str("buildId") && Hash(current) == b.Installed, "安装后文件或构建已变更，停止回退");
        using var stage = new PrivateStage();
        string[] targets = [id]; var action = "uninstall";
        if (b.Previous != null)
        {
            Require(Sha(b.Previous), "旧版摘要无效");
            var old = stage.PathFor(id + ".zip");
            File.Copy(ctx.At(Store + b.Previous + ".zip"), old);
            Require(Hash(old) == b.Previous, "备份不匹配");
            targets = await NativeTargets(ctx, [id], stage); action = "install";
        }
        var preview = await NativePlan(ctx, action, targets);
        var text = id + (b.Previous == null ? "　撤销新安装" : "　恢复 " + b.Version + (b.Enabled ? "" : " 并停用"));
        if (await ask(IsPatch(id)?"游戏版本补丁 · 回退":"原生模组回退", text + "\n" + OpenWt.Summary(preview), ["确认回退"]) != 0) return "已取消";
        Build(ctx); Require(Hash(current) == b.Installed, "预览后文件已变化");
        await ctx.Tool(OpenWt.ModTool, ["apply", action, .. targets, "--token", preview.Str("token")]);
        File.Delete(receipt);
        if (b.Previous != null && !b.Enabled)
        {
            try
            {
                var disable = await NativePlan(ctx, "disable", [id]);
                await ctx.Tool(OpenWt.ModTool, ["apply", "disable", id, "--token", disable.Str("token")]);
            }
            catch (Exception e) { throw new IOException("旧版已恢复，请在模组管理中核对停用状态。" + e.Message); }
        }
        return Last = "已回退 " + id;
    }
}
