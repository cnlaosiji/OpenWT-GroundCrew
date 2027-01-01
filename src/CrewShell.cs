// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

record CrewPrefs(string Channel = "stable", bool Auto = true, bool AutoDownload = false, string DownloadProxy = "");

sealed partial class Shell
{
    static string CrewConfig => Path.Combine(Home, "groundcrew.json");
    CrewPrefs crewPrefs = new();
    Envelope? ticket;
    CrewRelease? available;
    FileStream? temp;
    CancellationTokenSource? transfer;
    string installKey = "", installNotice = "";
    string phase = "idle", description = "", history = "";
    long received;
    bool initialCheck, health;
    void LoadCrew()
    {
        if (smokeResult != null || health) return;
        crewPrefs = LoadRoute(CrewConfig);
        history = CrewUpdate.Last();
    }
    internal static CrewPrefs ReadPrefs(string file)
    {
        CrewPrefs saved;
        try { saved = Parse<CrewPrefs>(TextFile(file, 8192)); } catch { return new(); }
        try { saved = saved with { DownloadProxy = DownloadRoute.Normalize(saved.DownloadProxy) }; }
        catch (InvalidDataException) { saved = saved with { DownloadProxy = "" }; }
        if (saved.Channel == "stable") return saved;
        if (saved.Channel != "beta") return saved with { Channel = "stable" };
        var stable = saved with { Channel = "stable" };
        try { Atomic(file, stable); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return stable;
    }
    internal static CrewPrefs LoadRoute(string file)
    {
        var saved = ReadPrefs(file);
        try { DownloadRoute.Configure(saved.DownloadProxy); }
        catch (InvalidDataException) { DownloadRoute.Configure(""); return saved with { DownloadProxy = "" }; }
        return saved;
    }
    internal static CrewPrefs SaveRoute(string file, CrewPrefs current, string? value, bool direct)
    {
        var address = direct ? "" : DownloadRoute.Normalize(value);
        Require(direct || address.Length > 0, "请输入 HTTPS 站点根地址。");
        var next = current with { DownloadProxy = address };
        // Do not activate a route if writing the preference fails.
        Atomic(file, next);
        try { DownloadRoute.Configure(address); }
        catch (InvalidDataException) { Atomic(file, current); throw; }
        return next;
    }
    object CrewView() => new
    {
        current = CrewUpdate.Current,
        bound = CrewUpdate.Bound,
        runningBeta = CrewUpdate.IsBeta, betaOffer, betaStatus, betaKey, rollbackVersion, rollbackKey, stableOffer,
        crewPrefs.Channel,
        crewPrefs.Auto,
        crewPrefs.AutoDownload,
        crewPrefs.DownloadProxy,
        patchRoutes = PatchRoutes(),
        phase,
        received,
        available,
        description, errorId=UpdateReport(description.Length>0?description:installNotice),
        installKey,
        installNotice,
        history
    };
    void NotifyCrew() => Send(new { type = "crew", crew = CrewView() });
    void ResetCrew()
    {
        installKey = installNotice = "";
        temp?.Dispose(); temp = null; ticket = null; available = null; received = 0; phase = "idle"; description = "";
    }
    void BeginCheck()
    {
        if (health || smokeResult != null || initialCheck) return;
        initialCheck = true;
        StartDiscovery();
        if (crewPrefs.Auto && CrewUpdate.Bound) _ = AutoCrew();
    }
    async Task AutoCrew()
    {
        await ManageCrew(new Command("gc-check"));
        if (IsLoaded && !CrewUpdate.IsBeta && ticket?.Channel == "stable" && crewPrefs.Auto && crewPrefs.AutoDownload && phase == "available")
            await ManageCrew(new Command("gc-download"));
    }
    async Task ManageCrew(Command c)
    {
        if (c.Action == "gc-link")
        {
            try { System.Windows.Clipboard.SetText(CrewRelease.Repo); Send(new { type = "crew-link", ok = true }); }
            catch { Send(new { type = "crew-link", ok = false }); }
            return;
        }
        if (c.Action == "gc-pause")
        {
            if (phase == "loading") transfer?.Cancel();
            return;
        }
        if (c.Action is "gc-proxy-save" or "gc-proxy-direct")
        {
            string? error = null;
            if (transfer != null || writing || busy || phase == "arming") error = "请等当前操作完成后再保存。";
            else try { crewPrefs = SaveRoute(CrewConfig, crewPrefs, c.Value, c.Action == "gc-proxy-direct"); }
                catch (InvalidDataException) { error = "请输入可信的 HTTPS 根地址，不带路径或参数。"; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = "保存失败，请检查配置目录权限。"; }
            Send(new { type = "crew-route", crew = CrewView(), error });
            return;
        }
        if (c.Action == "gc-install")
        {
            // A rejected click is never queued. Only a new, explicit confirmation
            // can start the hand-off, even if an old message is delivered twice.
            if (phase == "arming") return;
            string? reason = writing ? "正在写入文件，本次未更新。请稍后重试。"
                : busy ? "其他操作正在进行，本次未更新。请稍后重试。"
                : transfer != null ? "更新任务正在进行，本次未更新。请稍后重试。"
                : phase != "ready" || ticket == null || temp == null || !CrewUpdate.Bound
                    ? "尚未准备好更新文件，本次未更新。请返回检查更新。"
                : installKey.Length == 0 || c.Id != installKey || c.Value != null || c.On
                    ? "确认已过期，本次未更新。请核对版本后重试。"
                : state?.Running == true || waitingStart ? "游戏仍在运行或启动中，本次未更新。请退出游戏后重试。"
                : state?.Recovery == true ? "存在未完成的任务，本次未更新。请先恢复任务再重试。"
                : null;
            if (reason != null)
            {
                if (phase == "ready" && c.Id == installKey) installKey = Guid.NewGuid().ToString("N");
                installNotice = reason;
                NotifyCrew();
                return;
            }
            installKey = installNotice = "";
        }
        else if (transfer != null || writing || busy || phase == "arming")
        {
            if (c.Action is "gc-rollback-confirm" or "gc-beta-accept") DiscoveryMessage("操作进行中，请稍后重试。");
            return;
        }
        using var job = new CancellationTokenSource();
        transfer = job;
        try
        {
            switch (c.Action)
            {
                case "gc-channel":
                case "gc-auto":
                case "gc-autodownload":
                    Require(c.Action != "gc-autodownload" || (!CrewUpdate.IsBeta && CrewUpdate.Bound && crewPrefs.Auto), "请先绑定公钥并开启启动时检查");
                    var next = c.Action switch
                    {
                        "gc-auto" => crewPrefs with { Auto = c.On, AutoDownload = c.On && crewPrefs.AutoDownload },
                        "gc-autodownload" => crewPrefs with { AutoDownload = c.On },
                        _ => crewPrefs with { Channel = c.Value! }
                    };
                    Require(next.Channel == "stable", "配置无效");
                    Atomic(CrewConfig, next);
                    if (next.Channel != crewPrefs.Channel) ResetCrew();
                    crewPrefs = next; if(!next.Auto) CancelPatchDiscovery(); break;
                case "gc-discard":
                    if (phase is not ("ready" or "paused" or "retry")) return;
                    goto case "gc-check";
                case "gc-check":
                    ResetCrew(); phase = "checking"; stableOffer = null; _ = CheckBeta(); NotifyCrew();
                    ticket = await CrewUpdate.Check("stable", job.Token);
                    available = ticket.Read();
                    phase = CrewUpdate.CanInstall(available) ? "available" : "current";
                    if (phase == "available") stableOffer = available;
                    break;
                case "gc-rollback-confirm":
                    if (!CrewUpdate.IsBeta || rollbackKey.Length == 0 || c.Id != rollbackKey || !c.On ||
                        state?.Running == true || waitingStart || state?.Recovery == true)
                    { DiscoveryMessage("未回退，请退出游戏并重新确认。"); return; }
                    writing = true;
                    ResetCrew(); phase = "arming"; rollbackKey = "";
                    try
                    {
                        NotifyCrew();
                        if (await Task.Run(Rescue.Busy))
                        { phase = "error"; description = "请退出游戏并完成待处理任务后重试。"; _ = FindRollback(); return; }
                        await CrewUpdate.ArmRollback();
                    }
                    catch
                    {
                        phase = "error"; description = "回退失败，请检查稳定版备份及目录权限。";
                        _ = FindRollback(); return;
                    }
                    finally { writing = false; }
                    Close(); return;
                case "gc-beta-accept":
                    if (!c.On || betaKey.Length == 0 || c.Id != betaKey || betaTicket == null ||
                        phase is "ready" or "paused" or "retry")
                    { DiscoveryMessage("状态已变化，请重新查看测试版。"); return; }
                    ResetCrew(); ticket = betaTicket; available = ticket.Read();
                    Require(available.Channel == "beta" && CrewUpdate.CanInstall(available), "请重新检查测试版");
                    betaKey = ""; phase = "available"; goto case "gc-download";
                case "gc-download":
                    Require(phase is "available" or "paused" or "retry" && ticket != null, "请先检查更新");
                    temp ??= CrewUpdate.Temp();
                    phase = "loading"; description = ""; NotifyCrew();
                    var file = temp;
                    await Task.Run(() => CrewUpdate.Download(ticket!, file, n => Dispatcher.BeginInvoke(() =>
                    {
                        if (phase == "loading" && ReferenceEquals(file, temp)) { received = n; NotifyCrew(); }
                    }), job.Token));
                    received = file.Length; phase = "ready";
                    installKey = Guid.NewGuid().ToString("N"); installNotice = ""; break;
                case "gc-install":
                    Require(phase == "ready" && ticket != null && temp != null && CrewUpdate.Bound, "请先下载并校验启动器");
                    Require(state?.Running != true && !waitingStart && state?.Recovery != true, "请等待游戏退出并完成中断事务");
                    writing = true; phase = "arming"; description = "";
                    try { NotifyCrew(); await Task.Run(() => CrewSwap.Arm(ticket!, temp!)); }
                    finally { writing = false; }
                    Close(); return;
                default: return;
            }
        }
        catch (Exception ex)
        {
            if (phase == "loading" && temp != null)
            {
                received = temp.Length; phase = job.IsCancellationRequested ? "paused" : "retry";
            }
            else if (phase == "arming")
            {
                if (ex is InvalidDataException) { ResetCrew(); phase = "error"; }
                else { phase = "ready"; installKey = Guid.NewGuid().ToString("N"); }
                installNotice = ex switch
                {
                    UnauthorizedAccessException => "本次未更新。请检查启动器目录的写入权限后重试。",
                    OperationCanceledException => "退出准备超时，本次未更新。请稍后重试。",
                    InvalidDataException => "更新校验失败，本次未更新。请返回重新检查更新。",
                    _ => "未能准备退出，本次未更新。请检查文件是否被占用后重试。"
                };
                return;
            }
            else phase = "error";
            description = job.IsCancellationRequested ? "" : ex switch
            {
                System.Net.Http.HttpRequestException => "无法连接更新源，请检查网络后重试。",
                OperationCanceledException => "连接超时，请稍后重试。",
                UnauthorizedAccessException => "没有更新目录的写入权限。",
                _ => Reports.Clean(ex.Message)
            };
        }
        finally
        {
            transfer = null;
            if (!IsLoaded) temp?.Dispose();
            else NotifyCrew();
        }
    }
    void StopCrew()
    {
        discovery.Cancel();
        transfer?.Cancel();
        if (transfer == null) temp?.Dispose();
    }
    async Task Probe()
    {
        Display();
        for (int i = 0; i < 50; i++)
        {
            await Task.Delay(100);
            var value = await web.CoreWebView2.ExecuteScriptAsync("!!(document.querySelector('#tools [data-action=crew]') && document.querySelector('footer').innerText.includes('v'+data.crew.current) && document.querySelector('#content').childElementCount)");
            if (value == "true") { System.Windows.Application.Current.Shutdown(0); return; }
        }
        System.Windows.Application.Current.Shutdown(5);
    }
}
