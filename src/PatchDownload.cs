// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class Shell
{
    // Public endpoints are build-time choices, never discovered or probed at runtime.
    static readonly string[] PatchSites = ["https://gh-proxy.org","https://ghproxy.net"];
    sealed record PatchRoute(string Id, string Host, bool Custom)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public string Root => "https://" + Host;
    }
    PatchRoute[] PatchRoutes()
    {
        var routes = new List<PatchRoute>();
        void Add(string address, bool custom)
        {
            try {
                var site=FixesTransport.Normalize(address);
                if(site.Length==0)return;
                var host=new Uri(site).IdnHost;
                if(routes.Any(r=>r.Host==host))return;
                var key=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(site)))[..16];
                routes.Add(new(key,host,custom));
            }catch(InvalidDataException){ /* old settings can remain valid for other services */ }
        }
        foreach(var site in PatchSites)Add(site,false);
        Add(crewPrefs.DownloadProxy,true);
        return routes.ToArray();
    }

    sealed class DownloadDialog(PatchRoute[] routes, CancellationTokenSource source)
    {
        public readonly string Id=Guid.NewGuid().ToString("N");
        public readonly PatchRoute[] Routes=routes;
        public readonly CancellationTokenSource Source=source;
        public TaskCompletionSource<string?>? Answer;
        public CancellationToken OfferToken;
        public string Route="";
    }
    DownloadDialog? patchDownload;
    void PatchReply(Command c)
    {
        var d=patchDownload;
        if(d==null||c.Id!=d.Id||c.On||d.Source.IsCancellationRequested)return;
        if(c.Action=="patch-cancel"){d.Source.Cancel();return;}
        if(d.Answer==null||d.OfferToken.IsCancellationRequested)return;
        if(c.Action=="patch-direct"&&c.Value==null)d.Answer.TrySetResult("");
        if(c.Action=="patch-accelerate"&&d.Routes.SingleOrDefault(r=>r.Id==c.Value) is {} route)
            if(d.Answer.TrySetResult(route.Root))d.Route=route.Host;
    }

    async Task<FixesTransport.Lease> FetchPatch(Fixes fixes,FixesTransport.Release release,string? routeId,CancellationToken token)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(token);
        var d=new DownloadDialog(PatchRoutes(),stop);
        var selected=d.Routes.SingleOrDefault(r=>r.Id==routeId);
        Require(routeId==null||selected!=null,"线路已更改，请重新选择");
        d.Route=selected?.Host??"";
        patchDownload=d;
        bool Live()=>patchDownload==d&&IsLoaded&&!stop.IsCancellationRequested;
        var watch=Stopwatch.StartNew();
        void Report(FixesTransport.Status? s)
        {
            if(!Live())return;
            var via=s?.ViaProxy??(selected!=null);
            Send(new{type="patch-transfer",id=d.Id,stage=s?.Stage??"连接下载站",received=s?.Received??0,
                total=s?.Total??0,seconds=(int)watch.Elapsed.TotalSeconds,route=via?d.Route:"GitHub 直连",fallback=s?.Fallback??false});
        }
        async Task<string?> Offer(FixesTransport.Status status,CancellationToken expiry)
        {
            if(!Live()||expiry.IsCancellationRequested)return null;
            d.OfferToken=expiry;
            var answer=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            d.Answer=answer;
            using var expire=expiry.Register(()=>answer.TrySetResult(null));
            using var cancel=stop.Token.Register(()=>answer.TrySetResult(null));
            try{
                if(!Live()||expiry.IsCancellationRequested)return null;
                Report(status);
                Send(new{type="patch-choice",id=d.Id,routes=d.Routes,failed=status.NetworkFailed});
                return await answer.Task;
            }finally{
                d.Answer=null;
                if(Live())Send(new{type="patch-resume",id=d.Id});
            }
        }
        Task<string?> OnSlow(FixesTransport.Status s,CancellationToken expiry)=>
            Dispatcher.InvokeAsync(()=>Offer(s,expiry)).Task.Unwrap();
        try{
            Report(null);
            var files=await FixesTransport.FetchAsync(release,OnSlow,new Progress<FixesTransport.Status>(Report),stop.Token,selected?.Root);
            if(!Live()){files.Dispose();throw new OperationCanceledException();}
            fixes.TransferRoute=files.ViaProxy?d.Route:"";
            return files;
        }
        finally{
            patchDownload=null;
            d.Answer?.TrySetResult(null);
        }
    }
}
