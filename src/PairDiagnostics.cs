// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Only constants and versions from successful checks may reach the dialog or TXT.
sealed partial class LaunchDiagnostics
{
    internal enum PairPart { Detect, Patch, Identity, StageTools, Service, ServiceResult, Setup, Library, Compare }
    internal PairPart Part { get; set; }
    string patchLabel = "未核实", aiLabel = "未核实";
    internal void VerifiedPatch(string version)
    {
        if (result!="未完成") return;
        patchLabel = version == "" ? "未安装" : FixesTransport.ValidVersion(version) ? "已安装 v"+version : "未核实";
    }
    internal void VerifiedAi(string version)
    {
        if(version is "2.0.1" or "2.1.0" or "2.1.1" or "2.1.2" or "2.1.3" or LocalR5.Version) aiLabel="已安装 v"+version;
    }
    string Versions => $"综合补丁 {patchLabel} · 陆战 AI {aiLabel}";
    string PairSummary = "其他模组状态  未核实";
    static Issue? PairReason(string code) => code switch
    {
        "access" => new("pair-access","AI 检查无法访问所需文件。","检查文件占用和目录读写权限，再点「环境检查」。"),
        "busy" => new("pair-busy","游戏或更新任务仍在运行。","等待任务结束后重试，有恢复提示时请先完成恢复。"),
        "build" => new("pair-build","当前游戏构建与 AI 配套要求不符。","核对所选游戏目录和 OpenWT 版本。"),
        "patch" => new("pair-patch","AI 所需的综合补丁未通过校验。","请在「游戏版本补丁」刷新本地状态。"),
        "identity" => new("pair-identity","AI 文件与已安装版本不匹配。",Preserve),
        "receipt" => new("pair-receipt","AI 安装记录未通过核验。",Preserve),
        "backup" => new("pair-backup","无法核实 AI 安装前的备份。",Preserve),
        "config" => new("pair-config","模组配置与安装记录不符。",Preserve),
        "registry" => new("pair-registry","模组加载记录与当前组合不符。",Refresh),
        "selection" => new("pair-selection","模组组合发生变化，未能核实启动条件。",Preserve),
        "conflict" => new("pair-conflict","存在冲突或无效的模组。","请在「模组管理」查看冲突详情，再点「环境检查」。"),
        "cache" => new("pair-cache","当前模组的合成缓存未通过检查。",Refresh),
        _ => null
    };
    void Summary(JsonObject r)
    {
        static int? Count(JsonNode? item) =>
            item is JsonValue v && v.TryGetValue<int>(out int n) && n is >=0 and <=1000000 ? n : null;
        if (Count(r["otherEnabledCount"]) is int on && Count(r["otherDisabledCount"]) is int off &&
            Count(r["missingResourceCount"]) is int missing)
            PairSummary=$"其他模组  已加载 {on} · 已停用 {off}\n缺失资源记录  {missing}（含历史记录）";
    }
    string PairLocation => Part switch
    {
        PairPart.Patch => "复核综合补丁",
        PairPart.Identity => "核对 AI 文件与安装回执",
        PairPart.StageTools => "准备 AI 检查工具",
        PairPart.Service => "执行 AI 启动前检查",
        PairPart.ServiceResult when first?.Code is "pair-selection" or "pair-conflict" => "核对模组组合",
        PairPart.ServiceResult when first?.Code=="pair-cache" => "核对合成缓存",
        PairPart.ServiceResult when first?.Code=="pair-identity" => "核对 AI 文件",
        PairPart.ServiceResult when first?.Code is "pair-mod-state" or "pair-config" or "pair-backup" => "核对 AI 回退记录",
        PairPart.ServiceResult when first?.Code=="pair-registry" => "核对模组加载记录",
        PairPart.ServiceResult => "AI 检查工具返回结果",
        PairPart.Setup => "匹配 AI 与补丁版本",
        PairPart.Library => "读取原生模组库",
        PairPart.Compare => "比对模组启用状态",
        _ => "识别本地 AI"
    };
    const string Refresh = "打开「下载中心 → 刷新状态」，查看陆战 AI 详情。仍失败时，请在启动器设置中导出日志。";
    const string Preserve = "请保留当前模组和设置，在启动器设置中导出日志反馈。";
    internal void ServiceResult(JsonObject r)
    {
        // 0.7.6 folds several prelaunch failures into invalid_data. Narrow
        // that code only for the exact response of the pinned service.
        if(r.Str("id")!=SignedIndex.Fire) return;
        Summary(r);
        if(r.Flag("ok")) return;
        if (r["reasonCode"] is JsonValue v && v.TryGetValue<string>(out var reasonCode))
            first ??= PairReason(reasonCode);
        var code=r.Str("errorCode");
        if (code=="" || code!=r.Str("code") || code!=r.Str("state")) return;
        var reason=r.Str("message");
        first ??= code switch
        {
            "invalid_data" when reason=="其他模组或设置已变化，已保留现状" && r.Str("error")==reason =>
                new("pair-selection","未能核实当前模组组合与 AI 安装记录。",Preserve),
            "invalid_data" when reason=="原生选择与注册表不一致，等待同步。" =>
                new("pair-registry","原生模组选择与加载记录不同步。",Refresh),
            "rollback_blocked" when reason=="安装后配置或注册表有额外改动" && r.Str("error")==reason =>
                new("pair-config","模组配置或加载记录的文件内容有变化，无法核实回退状态。",Preserve),
            "invalid_data" or "io_error" when reason.StartsWith("[WinError 32]",StringComparison.Ordinal) => Known("WinError 32]"),
            "invalid_data" or "io_error" when reason.StartsWith("[WinError 5]",StringComparison.Ordinal) => Known("PermissionError"),
            "invalid_data" or "io_error" when reason.StartsWith("[Errno 13]",StringComparison.Ordinal) =>
                new("pair-access","AI 检查无法访问所需文件，可能被占用或权限不足。","请关闭正在编辑游戏文件的程序，检查目录读写权限，再点「环境检查」。"),
            "rollback_blocked" => new("pair-backup","AI 回退记录未通过核验。",Preserve),
            "busy" or "recovery_required" => new("pair-busy","AI 检查遇到正在运行或未完成的任务。","请等待任务结束后刷新状态，如提示恢复，请先完成恢复。"),
            "conflict" => new("pair-conflict","AI 检查报告模组冲突或无效项。",Refresh),
            "unsafe_path" => new("pair-path","AI 检查发现不支持的文件路径。","请检查游戏所在目录及临时目录是否为本地普通目录。"),
            "build_mismatch" or "runtime_required" => new("pair-runtime","AI 检查所需的构建或运行环境不匹配。",Refresh),
            _ => null
        };
    }
    Issue PairFailure(Exception ex)
    {
        if (Part==PairPart.Patch && ex is InvalidDataException && ex.Message=="请先在「游戏版本补丁」安装综合补丁 0.1.8。")
            return new("pair-patch-level","此陆战 AI 需要综合补丁 0.1.8。","在「游戏版本补丁」核对适用版本并更新。");
        if (Part==PairPart.Patch) return new("pair-patch","AI 检查期间复核综合补丁失败。","在「游戏版本补丁」刷新本地状态，核对已安装版本。");
        if (Part==PairPart.Setup) return new("pair-compat","当前 AI 与综合补丁版本不匹配。",Refresh);
        if (Part==PairPart.Identity && ex is InvalidDataException or JsonException or InvalidOperationException)
            return new("pair-receipt","AI 文件或安装记录未通过核验。",Preserve);
        if (Part==PairPart.Compare && ex is InvalidDataException or InvalidOperationException)
            return new("pair-library","原生模组库和 AI 安装记录不一致。",Refresh);
        if (Part==PairPart.ServiceResult && ex is JsonException)
            return new("pair-response","无法读取 AI 检查工具的返回结果。",Refresh);
        return new("pair-check","陆战 AI 配套检查未通过，具体原因尚未确定。",Refresh);
    }
}
