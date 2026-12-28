namespace Wop;

record CrewPrefs(string Channel = "stable", bool Auto = false, bool AutoDownload = false);

sealed partial class Shell
{
    static string CrewConfig => Path.Combine(Home, "groundcrew.json");
    CrewPrefs crewPrefs = new();
    Envelope? ticket;
    CrewRelease? available;
    FileStream? temp;
    CancellationTokenSource? transfer;
    string phase = "idle", description = "", history = "";
    long received;
    bool initialCheck, health;
    void LoadCrew()
    {
        if (smokeResult != null || health) return;
        try
        {
            var saved = Parse<CrewPrefs>(TextFile(CrewConfig, 8192));
            if (saved.Channel is "stable" or "beta") crewPrefs = saved;
        }
        catch { }
        history = CrewUpdate.Last();
    }
    object CrewView() => new
    {
        current = CrewUpdate.Current,
        bound = CrewUpdate.Bound,
        crewPrefs.Channel,
        crewPrefs.Auto,
        crewPrefs.AutoDownload,
        phase,
        received,
        available,
        description,
        history
    };
    void NotifyCrew() => Send(new { type = "crew", crew = CrewView() });
    void ResetCrew()
    {
        temp?.Dispose(); temp = null; ticket = null; available = null; received = 0; phase = "idle"; description = "";
    }
    void BeginCheck()
    {
        if (health || smokeResult != null || initialCheck) return;
        initialCheck = true;
        if (crewPrefs.Auto && CrewUpdate.Bound) _ = AutoCrew();
    }
    async Task AutoCrew()
    {
        await ManageCrew(new Command("gc-check"));
        if (IsLoaded && crewPrefs.Auto && crewPrefs.AutoDownload && phase == "available")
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
        if (transfer != null || writing || busy) return;
        using var job = new CancellationTokenSource();
        transfer = job;
        try
        {
            switch (c.Action)
            {
                case "gc-channel":
                case "gc-auto":
                case "gc-autodownload":
                    Require(c.Action != "gc-autodownload" || (CrewUpdate.Bound && crewPrefs.Auto), "请先绑定公钥并开启启动时检查");
                    var next = c.Action switch
                    {
                        "gc-auto" => crewPrefs with { Auto = c.On, AutoDownload = c.On && crewPrefs.AutoDownload },
                        "gc-autodownload" => crewPrefs with { AutoDownload = c.On },
                        _ => crewPrefs with { Channel = c.Value! }
                    };
                    Require(next.Channel is "stable" or "beta", "更新通道无效");
                    Atomic(CrewConfig, next);
                    if (next.Channel != crewPrefs.Channel) ResetCrew();
                    crewPrefs = next; break;
                case "gc-check":
                    ResetCrew(); phase = "checking"; NotifyCrew();
                    ticket = await CrewUpdate.Check(crewPrefs.Channel, job.Token);
                    available = ticket.Read();
                    phase = available.Version == CrewUpdate.Current ? "current" : "available"; break;
                case "gc-download":
                    Require(phase is "available" or "paused" or "retry" && ticket != null, "请先检查更新");
                    temp ??= CrewUpdate.Temp();
                    phase = "loading"; description = ""; NotifyCrew();
                    var file = temp;
                    await Task.Run(() => CrewUpdate.Download(ticket!, file, n => Dispatcher.BeginInvoke(() =>
                    {
                        if (phase == "loading" && ReferenceEquals(file, temp)) { received = n; NotifyCrew(); }
                    }), job.Token));
                    received = file.Length; phase = "ready"; break;
                case "gc-install":
                    Require(phase == "ready" && ticket != null && temp != null && CrewUpdate.Bound, "请先下载并校验启动器");
                    Require(state?.Running != true && !waitingStart && state?.Recovery != true, "请等待游戏退出并完成中断事务");
                    writing = true; phase = "arming"; description = ""; NotifyCrew();
                    try { await Task.Run(() => CrewSwap.Arm(ticket!, temp!)); }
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
            else if (phase == "arming") phase = "ready";
            else phase = "error";
            description = job.IsCancellationRequested ? "" : ex switch
            {
                System.Net.Http.HttpRequestException => "无法连接更新源，请检查网络后重试。",
                OperationCanceledException => "连接超时，请稍后重试。",
                UnauthorizedAccessException => "没有更新目录的写入权限。",
                _ => ex.Message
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
