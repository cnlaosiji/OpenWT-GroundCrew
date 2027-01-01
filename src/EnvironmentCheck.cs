// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Never forward service prose, exception messages, input paths, or transaction IDs to reports.
sealed class EnvRefusal(string code):IOException("未能验证修复条件。")
{
    public string Code {get;}=EnvironmentCheck.Code(code);
}
sealed record EnvironmentReport(string Title,string Summary,string Details,bool CanUndo=false,bool Recovery=false);
static class EnvironmentCheck
{
    internal const string Receipt="work/groundcrew-wop.fc/installed.json", Intent="work/groundcrew-wop.fc/…/intent.json",
        Registry="work/mod-runtime/registry.json", Config="Mod/config.json", Pack="Mod/wop.fc.zip",
        Helper="core/wop_firecontrol.py", Roster="backend/task_actor_roster.py", Composer="core/session_composer.py";
    static readonly string[] Allowed=[Receipt,Registry,Config,Helper,Roster,Composer,Pack];
    static readonly Dictionary<string,string> Reasons=new(StringComparer.Ordinal){
        ["env_clean"]="没有发现需要清理的陆战 AI 配套。",
        ["env_intact"]="陆战 AI 配套完整。",
        ["env_orphan"]="AI 模组包已移除，配套文件仍在。",
        ["env_baseline"]="AI 主包和部分安装记录缺失，残留配套与已验证版本一致。",
        ["env_registry"]="AI 主包和开关已核实，模组登记不完整。",
        ["env_quarantine"]="AI 主包仍在，但缺少可靠的安装记录。",
        ["env_undo"]="将还原最近一次修复前的配套状态，原问题可能再次出现。",
        ["env_receipt"]="AI 安装回执无法核实。",
        ["env_intent"]="AI 安装事务记录无法核实。",
        ["env_backup"]="原始备份缺失或不匹配。",
        ["env_core"]="AI 核心文件与已知版本不符。",
        ["env_package"]="AI 模组包无法核实。",
        ["env_config"]="模组开关或加载顺序不一致。",
        ["env_library"]="原生模组库有冲突或无法核实。",
        ["env_host"]="当前游戏构建或运行组件不匹配。",
        ["env_lock"]="游戏或其他操作正在占用文件。",
        ["env_stale"]="文件或设置已变化，请重新检查。",
        ["env_evidence"]="现有记录不足以确认安全的修复方式。",
        ["env_unknown"]="暂时无法核实 AI 配套状态。"
    };
    static readonly Dictionary<string,string> Issues=new(StringComparer.Ordinal){
        ["mod_absent"]="缺少 Mod 目录",["package_absent"]="缺少 "+Pack,["config_absent"]="缺少 "+Config,
        ["config_empty"]="模组配置为空",["registry_absent"]="缺少 "+Registry,["registry_empty"]="模组登记为空",
        ["policy_absent"]="缺少 AI 策略登记",["ai_switch"]="检测到 AI 开关记录",["ai_history"]="检测到 AI 历史登记",
        ["helper_absent"]="缺少 "+Helper,["roster_stock"]="配车文件为原版",["composer_stock"]="合成器为基线版本",
        ["receipt_absent"]="缺少 "+Receipt,["intent_absent"]="缺少 "+Intent,["backup_absent"]="缺少原始备份",
        ["registry_stale"]="模组登记与当前状态不一致",["other_history"]="存在其他模组历史记录"
    };
    public static string Label(string path)=>path switch {
        Receipt=>"AI 安装回执（installed.json）", Intent=>"AI 安装事务记录（intent.json）",
        Registry=>"模组登记（registry.json）",Config=>"模组配置（config.json）",
        Pack=>"AI 主包（wop.fc.zip）",Helper=>"AI 助手（wop_firecontrol.py）",
        Composer=>"合成器（session_composer.py）",Roster=>"配车文件（task_actor_roster.py）",
        OpenWt.ModTool=>"原生模组工具", _=>"游戏运行组件"
    };
    public static string Code(string code)=>Reasons.ContainsKey(code)?code:"env_unknown";
    public static string Why(string code)=>Reasons[Code(code)];
    public static string Failure(Exception ex,string stage)=>stage+" · "+(ex switch {
        EnvRefusal e=>e.Code+" · "+Why(e.Code),
        FileNotFoundException or DirectoryNotFoundException=>"缺少文件或目录",
        UnauthorizedAccessException=>"文件访问受限",
        IOException when (ex.HResult&65535) is 32 or 33=>"文件被占用",
        JsonException=>"记录格式不正确",
        InvalidDataException when ex.Message=="请先在「游戏版本补丁」安装综合补丁 0.1.8。"=>"需要已验签的综合补丁 0.1.8",
        InvalidDataException when ex.Message=="原生模组工具未通过核验。"=>"原生模组工具未通过核验",
        InvalidDataException when ex.Message=="陆战 AI 运行环境已变化。"=>"游戏运行环境已变化",
        _=>"未通过核验"
    });
    // Missing files are observations, not proof of the cause or permission to modify them.
    public static string[] Missing(string? root)
    {
        var list=new List<string>();
        if(root==null)return [];
        void Inspect(string path,string display){
            try{
                var full=Inside(root,path);
                Plain(full);
                _=File.GetAttributes(full);
            }catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){list.Add(display);}
            catch(Exception){/* unreadable is not missing */}
        }
        foreach(string path in new[]{Pack,Receipt,Registry,Config,Helper,Roster,Composer,OpenWt.ModTool,"runtime/python/python.exe"})Inspect(path,path);
        try {
            var id=JsonNode.Parse(TextFile(Inside(root,Receipt),8192),null,new JsonDocumentOptions{AllowDuplicateProperties=false})?.Str("id");
            if(id!=null && Regex.IsMatch(id,@"\A[a-f0-9]{32}\z"))Inspect("work/groundcrew-wop.fc/"+id+"/intent.json",Intent);
        }catch(Exception){}
        return list.ToArray();
    }
    public static string[] Details(JsonObject doc)
    {
        var rows=new List<string>();
        if(doc["issues"] is JsonArray issues)
            foreach(var issue in issues.Take(32))
                if(Issues.TryGetValue(issue?.ToString()??"",out var text))rows.Add(text);
        return rows.Distinct().ToArray();
    }
    public static string[] Changes(JsonObject doc)
    {
        var list=doc["changed"]!.AsArray().Select(x=>x?.GetValue<string>()??"").ToArray();
        Require(list.Length>0&&list.Length==list.Distinct().Count()&&list.All(x=>Allowed.Contains(x)),"无法核实修复范围。");
        return list;
    }
    public static string Next(string code)=>code switch {
        "env_clean" or "env_intact"=>"未改动文件。如仍无法启动，请导出日志。",
        "env_host"=>"核对游戏目录和 OpenWT 1.0.2 版本。",
        "env_lock"=>"退出游戏和原生启动器后重试。",
        "env_library"=>"请在模组管理核对冲突，保留原有文件。",
        "env_stale"=>"请重新预览，确认后再操作。",
        _=>"保留现有文件，导出日志后反馈。"
    };
}
