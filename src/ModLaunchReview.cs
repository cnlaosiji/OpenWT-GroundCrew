// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed class ModGateProblem(string reason):IOException(reason);
sealed partial class OpenWt
{
    const string Changed="模组或配置已变化，请刷新后重新启动。";
    static string DisplayName(JsonObject row)
    {
        var label=Regex.Replace(row.Str("name"),@"[\p{C}\p{Z}]+"," ").Trim();
        if(label.Length>52)label=label[..52]+"…";
        return label.Length==0||label==row.Str("id")?row.Str("id"):label+" ("+row.Str("id")+")";
    }
    static string Consequence(string code)=>code switch {

        "version_compatibility"=>"作者声明的适用版本不匹配，功能可能异常",
        "missing_texture_pack" or "missing_dynmodel_desc"=>"可能缺少贴图或模型效果",
        "missing_modification" or "missing_weapon_preset"=>"部分改装或武器预设可能不可用",
        "missing_navmesh" or "missing_spawn_point" or "missing_spawn_points" or "missing_minimap"=>"地图、导航或出生点可能异常",
        "missing_asset" or "missing_blk"=>"部分资源可能无法显示或加载",
        _=>"原生检查提示兼容风险，部分功能可能异常"
    };
    static JsonObject[] EnabledRows(JsonObject library)
    {
        if(!library.Flag("ok")||library["mods"] is not JsonArray ||library.Str("cacheState")=="error")
            throw new ModGateProblem("原生模组预检未完成，请在模组管理刷新并核对加载状态。");
        if(library.Rows("conflicts").Any(c=>string.IsNullOrWhiteSpace(c.Str("winner"))))
            throw new ModGateProblem("存在未裁决的模组冲突，请先在模组管理选择生效的模组。");
        var rows=library.Rows("mods").Where(x=>x.Flag("enabled")&&!x.Flag("builtin")).ToArray();
        if(rows.Any(x=>x.Str("error")!=""||x.Flag("missing")))
            throw new ModGateProblem("已启用的模组缺失或校验失败，请在模组管理核对异常项。");
        return rows;
    }
    internal static string WarningText(JsonObject library,JsonObject linked)
    {
        var rows=EnabledRows(library);
        if(!linked.Flag("ok") || linked["errors"] is not JsonArray {Count:0} ||
           linked["warnings"] is not JsonArray warnings || linked["packages"] is not JsonObject packages)
            throw new ModGateProblem("模组资源与客户端版本不匹配或原生检查失败，请核对依赖和游戏资源。");
        var output=new List<string>();
        foreach(var row in rows)
        {
            string id=row.Str("id");
            if(row["waitingFor"] is JsonArray {Count:>0} waiting){
                var leaf=Regex.Split(waiting[0]?.ToString()??"", @"[/\\]").Last();
                var what=Regex.IsMatch(leaf,@"^[\p{L}0-9_. -]{1,85}$")?"缺少 "+leaf+(waiting.Count>1?" 等依赖":""):"等待依赖";
                output.Add(DisplayName(row)+"："+what+"，本次不生效");continue;
            }
            if(!row.Flag("active"))continue;
            if(!packages.ContainsKey(id))throw new ModGateProblem(Changed);
            var risks=warnings.OfType<JsonObject>().Where(w=>w.Str("modId")==id&&w.Str("severity")=="warning" && w.Str("code") is not ("missing_ui_icon" or "missing_localization"))
                .Select(w=>Consequence(w.Str("code"))).Distinct().ToList();
            if(library.Rows("conflicts").Any(c=>c.Flag("compatAutoResolved")&&c.Rows("candidates").Any(m=>m.Str("modId")==id)))
                risks.Add("加载顺序决定覆盖效果");
            if(risks.Count>0)output.Add(DisplayName(row)+"："+string.Join("；",risks));
        }
        int pending=rows.Count(r=>r["waitingFor"] is JsonArray {Count:>0});
        if(pending>0){
            int active=rows.Count(r=>r.Flag("active")&&r["waitingFor"] is not JsonArray {Count:>0});
            bool withAi=rows.Any(m=>m.Str("id")==SignedIndex.Fire&&m.Flag("active"));
            output.Insert(0,withAi?$"陆战 AI 已加载。其他模组中 {active-1} 个已加载，{pending} 个等待依赖。":
                $"{active} 个模组已加载，{pending} 个等待依赖。可先玩，稍后再补齐资源。");
        }
        return string.Join("\n",output);
    }
    // The approval applies to one observed selection. No remembered preferences.
    string SelectionStamp(JsonObject library)
    {
        var proof=new List<string>();
        foreach(var f in new[]{"Mod/config.json","work/mod-runtime/registry.json","work/mod-authoring/index.json"})
            proof.Add(Digest(At(f))??"-");
        foreach(var row in EnabledRows(library).OrderBy(m=>m.Str("id"),StringComparer.Ordinal)){
            var file=row.Str("source");
            proof.Add(row.ToJsonString());
            if(row.Str("scope")=="normal"&&file!=""&&Path.GetFileName(file)==file)
                proof.Add(Digest(At("Mod/"+file))??"-");
        }
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(proof)));
    }
    // Never exempt a companion merely because its name matches.
    string NoticeProof(JsonObject library,JsonObject gate)
    {
        var rows=library.Rows("mods").Where(x=>CI.Equals(x.Str("id"),Station.NoticeId)).ToArray();
        if(!gate.ContainsKey("noticeVerified")&&!gate.ContainsKey("noticeEnabled")&&rows.Length==0)return "";
        if(rows.Length!=1||!gate.Flag("noticeVerified")||gate["noticeEnabled"] is not JsonValue enabled||
           !enabled.TryGetValue<bool>(out var on))throw new ModGateProblem(Changed);
        var row=rows[0];
        const string name=Station.NoticeId+".zip";
        if(row.Str("id")!=Station.NoticeId||row.Str("scope")!="normal"||!CI.Equals(row.Str("source"),name)||
           row.Str("error")!=""||row.Flag("missing")||row.Flag("builtin")||row["waitingFor"] is JsonArray {Count:>0}||
           row["enabled"]?.GetValue<bool>()!=on||row["active"]?.GetValue<bool>()!=on)throw new ModGateProblem(Changed);
        var path=At("Mod/"+name);
        Plain(path);
        var sha=Digest(path);
        if(sha is not ("a31a4003971cbfb15edb90d62cec0f1a0fb5e35ccaf2dda69da6f808475b1486" or
                       "14f9894292bcabbc794e1b25282152ca27379e20eb8de72f906641ce8e002145"))throw new ModGateProblem(Changed);
        return sha+":"+on;
    }
    internal async Task<ProcessStartInfo?> PrepareDirect(Func<string,string,string[],Task<int>> ask)
        => await ReviewLaunch(ask) ? Entry(false) : null;
    internal async Task<bool> ReviewLaunch(Func<string,string,string[],Task<int>> ask)
    {
        if(!Fixes.Supported(this))return true;
        Available();
        var run=Recent;
        if(run!=null)run.Stage=LaunchDiagnostics.Phase.Pair;
        JsonObject? preview=null;
        if(ExistingPair.Present(this)){
            if(TrialAi.Current(this)){
                var result=await PairBridge.Run(this,"prelaunch",diagnostic:run,reviewSelection:true);
                if(result.Str("state")=="preview-launch")preview=result;
                else Require(PairBridge.AllowsLaunch(result),"陆战 AI 尚未就绪。");
                await ExistingPair.VerifySelection(this,run);
            }else await ExistingPair.BeforeLaunch(this);
        }
        if(run!=null)run.Stage=LaunchDiagnostics.Phase.Mods;
        var library=await Tool(ModTool,["library"]);
        var rows=EnabledRows(library);
        if(preview==null&&!rows.Any(x=>!PairBridge.Protected(x.Str("id"))&&x.Str("id")!=Station.NoticeId))return true;
        var epoch=Visits.Generation;
        var linked=await Tool(ModTool,["link"]);
        string summary=WarningText(library,linked);
        string notice="";
        if(preview!=null){
            var ids=PairBridge.VisualIds(preview);
            notice=NoticeProof(library,preview);
            var chosen=rows.Where(m=>m.Str("id")!=SignedIndex.Fire&&m.Str("id")!=Station.NoticeId).OrderBy(m=>m.Str("id"),StringComparer.Ordinal).ToArray();
            var pending=preview["waitingIds"]!.AsArray().Select(x=>x!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            bool native=pending.Count>0||preview["nativeIds"]!.AsArray().Count>0;
            if(!ids.SequenceEqual(chosen.Select(m=>m.Str("id")))||chosen.Any(m=>m.Flag("active")==pending.Contains(m.Str("id"))||
                pending.Contains(m.Str("id"))!=(m["waitingFor"] is JsonArray {Count:>0})||m.Str("scope")!="normal"||
                !CI.Equals(m.Str("source"),m.Str("id")+".zip")))throw new ModGateProblem(Changed);
            if(native){
                var names=chosen.Where(m=>m.Flag("active")).Select(m=>{
                    var name=Regex.Replace(m.Str("name"),@"[\p{C}\p{Z}]+"," ").Trim();
                    if(name.Length==0||chosen.Count(x=>x.Str("name")==m.Str("name"))>1)return DisplayName(m);
                    int suffix=name.IndexOf(" (",StringComparison.Ordinal);
                    return name.Length<=30?name:suffix is >0 and <=25?name[..suffix]:name[..25]+"…";
                }).ToArray();
                if(names.Length>0){
                    string heading="";
                    if(pending.Count>0&&summary.Contains('\n')){
                        int line=summary.IndexOf('\n')+1;
                        heading=summary[..line];summary=summary[line..];
                    }
                    string note=heading+"陆战 AI 与以下模组混用，载具或挂载效果可能异常。\n"+string.Join("、",names);
                    summary=summary==""?note:note+"\n"+summary;
                }
            }else{
            var vehicles=preview["vehicleIds"]!.AsArray().Select(x=>x!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
            if(chosen.Any(m=>vehicles.Contains(m.Str("id"))!=(m["vehicleCount"]?.GetValue<int>()>0)))throw new ModGateProblem(Changed);
            var names=chosen.Select(m=>m.Str("name")).ToArray();
            string note=(vehicles.Count==0?"陆战 AI 与以下 "+ids.Length+" 个资源尚未验证实战效果，可能显示异常。":
                $"陆战 AI 与以下 {vehicles.Count} 个载具包、{ids.Length-vehicles.Count} 个资源包混用，模型或瞄具可能显示异常。")+"\n"+
                string.Join("\n",chosen.Select(m=>"• "+(names.Count(n=>n==m.Str("name"))==1?m.Str("name"):DisplayName(m))));
            summary=summary==""?note:note+"\n"+summary;
            }
        }
        if(summary=="")return true;
        var stamp=await Task.Run(()=>SelectionStamp(library));
        if(Visits.Generation!=epoch)throw new ModGateProblem(Changed);
        if(await ask("模组兼容提示",summary,["本次继续启动"])!=0)return false;
        Available();
        if(epoch!=Visits.Generation)throw new ModGateProblem(Changed);
        var current=await Tool(ModTool,["library"]);
        if(await Task.Run(()=>SelectionStamp(current))!=stamp||epoch!=Visits.Generation)
            throw new ModGateProblem(Changed);
        // Re-run privileged gates after the player paused to decide.
        if(Recent!=null)Recent.Stage=LaunchDiagnostics.Phase.Patch;
        await Fixes.Refresh(this,true);
        if(preview!=null){
            if(run!=null)run.Stage=LaunchDiagnostics.Phase.Pair;
            var approved=await PairBridge.Run(this,"confirm-launch",token:preview.Str("token"),diagnostic:run);
            if(NoticeProof(current,approved)!=notice||!PairBridge.VisualIds(approved).SequenceEqual(PairBridge.VisualIds(preview)) ||
                !JsonNode.DeepEquals(approved["waitingIds"],preview["waitingIds"])||!JsonNode.DeepEquals(approved["nativeIds"],preview["nativeIds"]))throw new ModGateProblem(Changed);
            await ExistingPair.VerifySelection(this,run);
        }else if(ExistingPair.Present(this)){
            if(Recent!=null)Recent.Stage=LaunchDiagnostics.Phase.Pair;
            await ExistingPair.BeforeLaunch(this);
        }
        Available();
        if(epoch!=Visits.Generation)throw new ModGateProblem(Changed);
        return true;
    }
}
