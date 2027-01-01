// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class Shell
{
    readonly CancellationTokenSource discovery = new();
    Envelope? betaTicket;
    CrewRelease? betaOffer, stableOffer;
    int betaGeneration;
    string betaKey = "", betaStatus = "", rollbackVersion = "", rollbackKey = "";
    CrewNotice? announcement;
    bool fetchingResources;
    string resourceUrl = "";
    static string SeenFile => Path.Combine(Home, "announcement.json");
    static long Seen()
    {
        try { return Math.Max(0, Parse<long>(TextFile(SeenFile, 128))); }
        catch { return 0; }
    }
    void DiscoveryMessage(string message) => Send(new { type = "crew-toast", message });
    void StartDiscovery()
    {
        _ = LoadResources();
        _ = LoadNotice();
        if (CrewUpdate.IsBeta) _ = FindRollback();
    }
    async Task CheckBeta()
    {
        int generation = ++betaGeneration;
        betaTicket = null; betaOffer = null; betaKey = ""; betaStatus = "检查中…";
        try
        {
            var result = await CrewUpdate.Check("beta", discovery.Token);
            if (generation != betaGeneration || !IsLoaded) return;
            var item = result.Read();
            if (CrewUpdate.CanInstall(item))
            {
                betaTicket = result; betaOffer = item;
                betaKey = Guid.NewGuid().ToString("N"); betaStatus = "";
            }
            else betaStatus = "暂无更新";
        }
        catch (Exception e)
        {
            if (generation != betaGeneration) return;
            betaStatus = e is CrewUpdate.NoBetaException ? "暂无测试版" :
                e is InvalidDataException ? "测试版校验失败" : "测试版检查未完成";
        }
        if (IsLoaded) NotifyCrew();
    }
    async Task FindRollback()
    {
        rollbackKey = rollbackVersion = "";
        try { rollbackVersion = await Task.Run(() => CrewUpdate.RollbackVersion); }
        catch { return; }
        if (rollbackVersion.Length > 0) rollbackKey = Guid.NewGuid().ToString("N");
        if (IsLoaded) NotifyCrew();
    }
    async Task LoadResources()
    {
        if (fetchingResources) return;
        fetchingResources = true; resourceUrl = "";
        Send(new { type = "crew-resources", loading = true, available = false });
        try { resourceUrl = await CrewFeeds.Resources(discovery.Token); }
        catch { resourceUrl = ""; }
        fetchingResources = false;
        if (IsLoaded) Send(new { type = "crew-resources", loading = false, available = resourceUrl.Length > 0, display = Uri.TryCreate(resourceUrl, UriKind.Absolute, out var u) ? u.Host + u.AbsolutePath : "" });
    }
    async Task LoadNotice()
    {
        try { announcement = await CrewFeeds.Latest(discovery.Token); }
        catch { announcement = null; }
        if (IsLoaded) Send(new { type = "crew-notice", notice = announcement, unread = announcement != null && announcement.Id > Seen() });
    }
    void DiscoveryAction(Command c)
    {
        try
        {
            switch (c.Action)
            {
                case "notice-read":
                    if (announcement is { } notice && c.Id == notice.Id.ToString() && notice.Id > Seen())
                        Atomic(SeenFile, notice.Id);
                    return;
                case "gc-qq":
                    System.Windows.Clipboard.SetText("535533067"); DiscoveryMessage("已复制群号"); return;
                case "resources-refresh": _ = LoadResources(); return;
                case "resources-open" or "resources-copy":
                    if (resourceUrl.Length == 0) { DiscoveryMessage("请重新获取资源链接"); return; }
                    if (c.Action == "resources-copy")
                    {
                        System.Windows.Clipboard.SetText(resourceUrl); DiscoveryMessage("已复制 OpenWT 资源链接");
                    }
                    else System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(resourceUrl) { UseShellExecute = true });
                    return;
            }
        }
        catch { DiscoveryMessage(c.Action == "notice-read" ? "未能保存公告已读状态" : "操作未完成，请重试"); }
    }
}
