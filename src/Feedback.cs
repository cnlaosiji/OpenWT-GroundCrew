namespace Wop;

// No paths, display names, diagnostics, account data or free text are transmitted.
sealed record FeedbackDraft(string Kind, string EnvironmentText, string? Package, string? Build)
{
    public const string Prefix = "https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new?template=";
    static string Template(string kind) => kind switch
    {
        "launcher" => "01-launcher.yml",
        "patch" => "02-patch.yml",
        "gameplay" => "03-gameplay.yml",
        _ => throw new InvalidDataException("未知反馈类型")
    };
    public string Form => Prefix + Template(Kind) + "&environment=" + Uri.EscapeDataString(EnvironmentText)
        + (Package == null ? "" : "&package=" + Uri.EscapeDataString(Package))
        + (Build == null ? "" : "&build=" + Uri.EscapeDataString(Build));
    public string CopyText => "版本信息　" + EnvironmentText
        + (Package == null ? "" : "\n" + (Kind == "patch" ? "补丁" : "模组") + "　" + Package)
        + (Build == null ? "" : "\n本体构建　" + Build);

    static string? VersionText(string? s) => s != null && Regex.IsMatch(s, @"\A[vV]?[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}\+?\z") ? s : null;

    public static FeedbackDraft Create(string kind, Installation? state, bool open, string? build, string? id,
        string? installed, string? latest, bool? enabled)
    {
        _ = Template(kind);
        var env = "地勤站 " + CrewUpdate.Current;
        if (state != null) env += " / " + (open ? "OpenWT " : "WOP ") + (VersionText(state.BaseVersion) ?? "不清楚")
                              + " / 客户端 " + (VersionText(state.Engine) ?? "不清楚");
        string? approvedBuild = kind == "patch" && open && build != null &&
            Regex.IsMatch(build, @"\A[0-9]{1,5}(?:\.[0-9]{1,5}){3}-[0-9a-fA-F]{16}\z") ? build : null;
        string? package = null;
        if (kind != "launcher" && id != null && SignedIndex.ValidId(id))
        {
            var v = VersionText(installed); var next = VersionText(latest);
            package = id + " " + (v ?? (installed == null ? "未安装" : "版本不清楚"));
            if (next != null && next != v) package += v == null ? " · 目标 " + next : " → " + next;
            if (kind == "gameplay" && enabled.HasValue) package += enabled.Value ? "，已启用" : "，已停用";
        }
        return new(kind, env, package, approvedBuild);
    }
}

sealed partial class Shell
{
    (string Token, FeedbackDraft Draft)? feedback;
    FeedbackDraft MakeDraft(string kind, string? selected)
    {
        string? id = null, version = null, latest = null;
        bool? enabled = null;
        if (!string.IsNullOrEmpty(selected) && kind != "launcher" && SignedIndex.ValidId(selected))
        {
            var local = mods.FirstOrDefault(m => m.Id == selected);
            var row = open?.Library.Rows("mods").FirstOrDefault(m => m.Str("id") == selected && !m.Flag("missing"));
            var offer = open?.Center.Source.Index?.Mods.FirstOrDefault(m => m.Id == selected);
            bool patch = open?.Center.IsPatch(selected) == true;
            if ((kind == "patch") == patch && (local != null || row != null || offer != null))
            {
                id = selected;
                if (row != null) { version = row.Str("version"); enabled = row.Flag("enabled"); }
                else if (open == null && local != null) { version = local.Version; enabled = local.Enabled; }
                latest = offer?.Version;
            }
        }
        return FeedbackDraft.Create(kind, state, open != null, open?.Manifest.Str("buildId"), id, version, latest, enabled);
    }
    void FeedbackCommand(Command c)
    {
        if (c.Action == "feedback-preview")
        {
            feedback = null;
            var draft = MakeDraft(c.Id ?? "", c.Value);
            var token = Guid.NewGuid().ToString("N");
            feedback = (token, draft);
            Send(new { type = "feedback", token, draft.Kind, environment = draft.EnvironmentText, draft.Package, draft.Build });
            return;
        }
        if (c.Action == "feedback-close") { feedback = null; return; }
        if (feedback is not { } preview || preview.Token != c.Id) return;
        string message;
        try
        {
            if (c.Action == "feedback-copy")
            {
                if (smokeResult == null) System.Windows.Clipboard.SetText(preview.Draft.CopyText);
                message = "已复制预览中的版本信息";
            }
            else if (c.Action == "feedback-open")
            {
                feedback = null;
                if (smokeResult == null)
                {
                    using var browser = Process.Start(new ProcessStartInfo(preview.Draft.Form) { UseShellExecute = true });
                }
                message = "请在 GitHub 核对信息并亲自提交";
            }
            else return;
        }
        catch
        {
            feedback = preview;
            message = c.Action == "feedback-copy" ? "无法访问剪贴板，请手动选择版本信息。" : "无法打开浏览器，请复制版本信息并前往项目 Issues。";
        }
        Send(new { type = "feedback-result", message });
    }
}
