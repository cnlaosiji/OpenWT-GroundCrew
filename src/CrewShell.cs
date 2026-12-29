// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

record CrewPrefs(string Channel = "stable", bool Auto = false, bool AutoDownload = false, string DownloadProxy = "");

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
        if (saved.Channel != "beta") return new();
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
        crewPrefs.Channel,
        crewPrefs.Auto,
        crewPrefs.AutoDownload,
        crewPrefs.DownloadProxy,
        patchRoutes = PatchRoutes(),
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
                    Require(next.Channel == "stable", "首测仅支持稳定版");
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
