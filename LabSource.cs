#if GROUND_LAB
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
namespace Wop;

// Only compiled in an explicitly isolated integration build. Never use the network here.
sealed class LabSource:HttpMessageHandler
{
    static string FeedDir=>Path.Combine(AppContext.BaseDirectory,"mock");
    static bool drop;
    static long resumed;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var url=request.RequestUri!.AbsoluteUri;
        foreach(var channel in new[]{"stable","beta"}){
            var index=CrewRelease.Index(channel);
            if(url==index||url==index+".sig"){
                var f=Path.Combine(FeedDir,Path.GetFileName(url));
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(File.ReadAllBytes(f))});
            }
        }
        Require(url.StartsWith(CrewRelease.Repo+"/releases/download/",StringComparison.Ordinal),"Unexpected test URL");
        if(drop){drop=false;throw new HttpRequestException("Simulated network outage");}
        var from=request.Headers.Range?.Ranges.Single().From??0;
        var file=File.OpenRead(Path.Combine(FeedDir,"OpenWTLauncher.exe"));
        file.Position=from;
        var res=new HttpResponseMessage(from==0?HttpStatusCode.OK:HttpStatusCode.PartialContent){Content=new StreamContent(file)};
        if(from>0){
            resumed=from;res.Content.Headers.ContentRange=new ContentRangeHeaderValue(from,file.Length-1,file.Length);
        }
        return Task.FromResult(res);
    }
    public static async Task<int> Cycle(){
        try{
            Require(File.Exists(Path.Combine(FeedDir,"isolated.fixture")),"Missing fixture");
            string channel=File.Exists(Path.Combine(FeedDir,"beta.json"))?"beta":"stable";
            var ticket=await CrewUpdate.Check(channel,CancellationToken.None);
            var entry=ticket.Read();
            using var partial=CrewUpdate.Temp();
            using var cancel=new CancellationTokenSource();
            try{
                await CrewUpdate.Download(ticket,partial,n=>{if(n>entry.Size/4)cancel.Cancel();},cancel.Token);
                throw new IOException("Pause failed");
            }catch(OperationCanceledException){}
            long paused=partial.Length;
            Require(paused>0&&paused<entry.Size,"Pause offset");
            drop=true;
            try{
                await CrewUpdate.Download(ticket,partial,_=>{},CancellationToken.None);
                throw new IOException("Offline test failed");
            }catch(HttpRequestException){}
            await CrewUpdate.Download(ticket,partial,_=>{},CancellationToken.None);
            Require(resumed==paused,"Range retry failed");
            Atomic(Path.Combine(FeedDir,"transfer.json"),new{from=CrewUpdate.Current,to=entry.Version,channel,paused,resumed,bytes=partial.Length});
            await CrewSwap.Arm(ticket,partial);
            return 0;
        }catch(Exception ex){File.WriteAllText(Path.Combine(FeedDir,"error.txt"),ex.ToString());return 8;}
    }
}
#endif
