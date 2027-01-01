// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Display freshness only. Transaction validation never consults this object.
sealed class VisitCache : IDisposable
{
    FileSystemWatcher? watcher;
    long epoch, libraryEpoch = -1, centerEpoch = -1, libraryAt, centerAt;
    public long Generation => Interlocked.Read(ref epoch);
    public void Dirty() => Interlocked.Increment(ref epoch);
    public void Watch(string root)
    {
        try
        {
            watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size };
            watcher.Changed += Changed; watcher.Deleted += Changed; watcher.Created += Changed;
            watcher.Renamed += (_,e) => { if (Relevant(e.OldName)||Relevant(e.Name)) Dirty(); };
            watcher.Error += (_,_) => { Dirty(); Dispose(); };
            watcher.EnableRaisingEvents = true;
        }
        catch { Dispose(); }
    }
    static readonly string[] Paths = ["Mod", "core", "backend", "manifests", "work/mod-runtime",
        "work/groundcrew-wop.fc", "work/"+Station.CumulativeId, "work/update-txn", "work/release-263.lock",
        "work/offline263-active.request", "client/config.blk", "OpenWT.exe",".wop-launcher"];
    static bool Relevant(string? name)
    {
        var path = name?.Replace('\\','/');
        return path == null || Paths.Any(p=>CI.Equals(p,path) || path.StartsWith(p+"/",StringComparison.OrdinalIgnoreCase));
    }
    void Changed(object sender, FileSystemEventArgs e) { if (Relevant(e.Name)) Dirty(); }
    public bool Fresh(bool center) => watcher != null && Generation == libraryEpoch &&
        Environment.TickCount64-libraryAt < 45000 &&
        (!center || Generation == centerEpoch && Environment.TickCount64-centerAt < 45000);
    public void Library(long observed) { libraryEpoch=observed; libraryAt=Environment.TickCount64; centerEpoch=-1; }
    public void Center(long observed) { centerEpoch=observed; centerAt=Environment.TickCount64; }
    internal async Task Inspect(OpenWt ctx,bool center,long before)
    {
        ctx.Available();
        if(!Fresh(false))
        {
            ctx.Center.ClearPair();
            await ctx.Refresh();
        }
        if(center)
        {
            bool valid=!Fixes.Supported(ctx) || await ctx.Fixes.Refresh(ctx);
            await ctx.Center.ReadPair(ctx);
            if(valid && ctx.Center.Pair.Str("state")!="error") Center(before);
        }
    }
    public void Dispose() => Interlocked.Exchange(ref watcher,null)?.Dispose();
}

sealed partial class Shell
{
    async Task Visit(OpenWt ctx,bool center)
    {
        var cache=ctx.Visits;
        if(cache.Fresh(center)) return;
        Send(new { type="visit", active=true });
        try
        {
            for(int pass=0;pass<2;pass++)
            {
                var before=cache.Generation;
                await cache.Inspect(ctx,center,before);
                if(!IsLoaded || open!=ctx)return;
                if(before!=cache.Generation && pass==0)continue;
                state=ctx.Info();
                mods=ReadMods(ctx);
                Display(before!=cache.Generation?"目录仍在变化，请稍后刷新。":null);
                return;
            }
        }
        finally { if(IsLoaded) Send(new {type="visit",active=false,center}); }
    }
}
