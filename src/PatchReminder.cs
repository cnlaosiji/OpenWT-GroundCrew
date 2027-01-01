// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class Shell
{
    CancellationTokenSource? reminder;
    void CancelPatchDiscovery()
    {
        reminder?.Cancel();
        reminder = null;
    }
    internal static bool AllowReminder(bool auto, bool offline, bool builtin, bool test) =>
        auto && !offline && builtin && !test;
    async Task DiscoverPatch(OpenWt ctx)
    {
#if !STATION_ISOLATED && !GROUND_LAB && !CATALOG_TEST
        bool Allowed() => IsLoaded && open == ctx && Fixes.Supported(ctx) &&
            AllowReminder(crewPrefs.Auto, ctx.Center.Source.Folder != null || ctx.Center.Source.CheckState=="offline",
                ctx.Fixes.OnBuiltin, health || smokeResult!=null);
        if (!Allowed() || reminder!=null) return;
        using var job = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        reminder = job;
        try
        {
            var marker=ctx.At("work/"+Station.CumulativeId+"/installed.json");
            var receipt=CrewRelease.Bounded(marker,8192);
            var answer = await Task.Run(()=>FixesTransport.LatestAsync(true,job.Token));
            while ((busy || writing) && reminder==job) await Task.Delay(120,job.Token);
            if(job.IsCancellationRequested || reminder!=job || !Allowed() || !receipt.SequenceEqual(CrewRelease.Bounded(marker,8192)) || ctx.Fixes.Suggest(answer) is not {} v) return;
            ctx.Fixes.Suggestion=v;
            Send(new {type="patch-tip",root=ctx.Root,installed=Fixes.Version,version=v});
        }
        catch (Exception) { /* Discovery cannot change the completed installation. */ }
        finally { if(reminder==job)reminder=null; }
#endif
    }
}
