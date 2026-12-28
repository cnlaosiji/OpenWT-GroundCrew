#if CATALOG_TEST
using System.Net;
using System.Net.Http;
namespace Wop;

sealed class CatalogLab:HttpMessageHandler
{
    public static string Mock="";
    static readonly List<string> Requests=[];
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        var url=request.RequestUri!.AbsoluteUri;
        Require(url==SignedIndex.Url||url==SignedIndex.Url+".sig"||url.StartsWith(SignedIndex.Repo+"/releases/download/"),"Unexpected connection");
        string name=Path.GetFileName(url);Requests.Add(name);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(File.OpenRead(Inside(Mock,name)))});
    }
    public static void Guard(string root){
        Require(Path.GetFileName(root)=="fixture" && File.ReadAllText(Inside(root,"groundcrew.fixture")).Trim()=="no game" &&
            File.ReadAllText(Inside(root,"OpenWT.exe")).Trim()=="isolated-stub" &&
            !Directory.EnumerateFileSystemEntries(Inside(root,"Save")).Any()&&!Directory.EnumerateFileSystemEntries(Inside(root,"Offline263/Save")).Any(),"Unsafe test root");
    }
    public static async Task<int> Run(string root,string inputs,string output,string mode){
        var passed=new List<string>();var prompts=new List<string>();var states=new List<object>();
        if(File.Exists(output))return 2;
        void Check(bool condition,string test){Require(condition,test);passed.Add(test);}
        void Progress(string label,int pct){}
        async Task Deny(Func<Task> task,string name){
            try{await task();}catch(Exception ex){passed.Add(name+" · "+ex.Message);return;}
            throw new IOException("Expected refusal: "+name);
        }
        Task<int> Accept(string title,string details,string[] buttons){
            prompts.Add(title+"\n"+details);Require(buttons.Length==1,"unexpected prompt");return Task.FromResult(0);
        }
        try{
            Guard(root);
            var ctx=new OpenWt(new Game(root),Path.Combine(root,"test.json"));
            var hub=ctx.Center;var source=hub.Source;
            Mock=Path.Combine(inputs,"v2","assets");
            var ct=CancellationToken.None;
            var zip=Inside(Mock,"wop.fc.zip");
            const string fc="wop.fc",sample="groundcrew.sample";
            if(mode=="--catalog-patch"){
                const string id="groundcrew.patch.demo";
                Mock=Path.Combine(inputs,"signed","assets");
                var old=Hash(ctx.At("Mod/"+id+".zip"));
                var normal=Hash(ctx.At("Mod/"+sample+".zip"));
                var manifest=Hash(ctx.At("manifests/client.json"));
                await source.Load(null,Progress,ct);
                await hub.Diagnose(ctx);
                JsonObject View()=>JsonSerializer.SerializeToNode(hub.View(ctx),Json)!.AsObject();
                states.Add(hub.View(ctx));
                Check(hub.IsPatch(id)&&!hub.IsPatch(sample)&&!hub.IsPatch(fc),"only exact signed category");
                var offer=source.Index!.Mods.Single(m=>m.Id==id);
                Check(!(offer with{Category="版本补丁 "}).VersionPatch && (offer with{Kind="paired"}).VersionPatch,"exact text independent of kind");
                Check(View().Str("patchUpdates")=="1","one compatible update");
                var actual=ctx.Manifest.Str("buildId");ctx.Manifest["buildId"]="different";
                Check(View().Str("patchUpdates")=="0","mismatched build not counted");
                ctx.Manifest["buildId"]=actual;
                hub.SetRule(ctx,id,"pin");Check(View().Str("patchUpdates")=="0","pin suppresses prompt");hub.SetRule(ctx,id,"pin");
                hub.SetRule(ctx,id,"ignore");Check(View().Str("patchUpdates")=="0","ignore suppresses prompt");hub.SetRule(ctx,id,"ignore");
                var restarted=new CatalogCenter(new Game(root));
                Check(restarted.IsPatch(id)&&restarted.Source.Index==null,"reverified offline identity without updates");
                await Deny(()=>hub.Install(ctx,[id,sample],Accept,Progress,()=>{},ct),"reject mixed install");
                await Deny(()=>hub.Install(ctx,[id],Accept,Progress,()=>{},ct),"reject normal install");
                await Deny(()=>ctx.Change("enable",[sample,id],Accept),"reject normal batch enable");
                await Deny(()=>ctx.Change("disable",[id,sample],Accept),"reject normal batch disable");
                await Deny(()=>{hub.CheckPreset(ctx,"all");return Task.CompletedTask;},"reject all preset");
                await Deny(()=>ctx.Enqueue([Inside(Mock,id+".zip")]),"reject queue");
                await hub.Install(ctx,[id],(t,d,b)=>Task.FromResult(-1),Progress,()=>throw new IOException("wrong commit"),ct,true);
                Check(Hash(ctx.At("Mod/"+id+".zip"))==old,"cancel leaves patch unchanged");
                await hub.Install(ctx,[id],Accept,Progress,()=>{},ct,true);
                Check(prompts[0].Contains("游戏版本补丁")&&prompts[0].Contains("非上游官方升级")&&prompts[0].Contains("本体版本不变"),"dedicated preview");
                await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(View().Str("patchUpdates")=="0"&&View().Rows("rows").Single(m=>m.Str("id")==id).Str("state")=="已是最新","up to date");
                await hub.SwitchPatch(ctx,id,Accept);await hub.Diagnose(ctx);
                Check(!View().Rows("rows").Single(m=>m.Str("id")==id).Flag("enabled"),"dedicated disable");
                await hub.SwitchPatch(ctx,id,Accept);await hub.Diagnose(ctx);
                Check(View().Rows("rows").Single(m=>m.Str("id")==id).Flag("enabled"),"dedicated enable");
                await hub.Undo(ctx,id,Accept);await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(!View().Rows("rows").Single(m=>m.Str("id")==id).Flag("enabled")&&Hash(ctx.At("Mod/"+id+".zip"))==old,"patch rolled back and disabled");
                Check(Hash(ctx.At("Mod/"+sample+".zip"))==normal&&Hash(ctx.At("manifests/client.json"))==manifest,"ordinary package and base untouched");
                Check(Requests.Skip(2).All(n=>n==id+".zip"),"only patch asset requested");
            }else if(mode=="--catalog-undo"){
                await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(hub.Pair.Flag("canRollback"),"paired rollback available");
                await hub.Undo(ctx,fc,Accept);
                await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(!File.Exists(ctx.At("Mod/wop.fc.zip"))&&File.Exists(ctx.At("Mod/"+sample+".zip")),"restore pair only");
                await hub.Undo(ctx,sample,Accept);
                await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(!File.Exists(ctx.At("Mod/"+sample+".zip")),"restore native");
            }else if(mode=="--catalog-checks"){
                await hub.Diagnose(ctx);await source.Load(Mock,Progress,ct);
                var offers=source.Index!.Mods;
                var native=offers.Single(m=>m.Id==sample);
                Check(CatalogCenter.Condition(ctx,native with{BuildId="unknown"},null,null,new())=="构建不匹配","reject wrong game build");
                Check(CatalogCenter.Condition(ctx,native,new JsonObject{["version"]="3.0.0"},null,new())=="本地较新","reject downgrade");
                await Deny(()=>{hub.Dependencies(ctx,[native],new(){[sample]=["not.present"]});return Task.CompletedTask;},"dependency unavailable");
                await Deny(()=>{hub.Dependencies(ctx,[native],new(){[sample]=["test.b"],["test.b"]=[sample]});return Task.CompletedTask;},"cycle refused");
                using var tmp=new PrivateStage();
                foreach(var id in new[]{"test.alpha","test.beta"}){
                    using var zipFile=ZipFile.Open(tmp.PathFor(id+".zip"),ZipArchiveMode.Create);
                    using var s=zipFile.CreateEntry("mod.json").Open();
                    JsonSerializer.Serialize(s,new {apiVersion=2,id,version="1.0.0",name=id,conflicts=new[]{id=="test.alpha"?"test.beta":"test.alpha"}});
                }
                var ids=new[]{"test.alpha","test.beta"};
                var args=await CatalogCenter.NativeTargets(ctx,ids,tmp);
                await Deny(()=>CatalogCenter.NativePlan(ctx,"install",args),"native simultaneous conflict");
                Check(!File.Exists(ctx.At("Mod/test.alpha.zip"))&&!File.Exists(ctx.At("Mod/test.beta.zip")),"no conflicting packages committed");
                using var abort=new CancellationTokenSource();abort.Cancel();
                await Deny(()=>source.Load(null,Progress,abort.Token),"cancelled HTTP check");
            }else if(mode=="--catalog-native"){
                var path=ctx.At("Mod/"+sample+".zip");
                var original=Hash(path);
                await hub.Diagnose(ctx);await source.Load(null,Progress,ct);
                states.Add(hub.View(ctx));
                Check(ctx.Library.Rows("mods").Single(m=>m.Str("id")==sample).Str("version")=="0.9.0","seed 0.9.0");
                await hub.Install(ctx,[sample],Accept,Progress,()=>{},ct);
                Check(Requests.Count==3&&Requests.Last()==sample+".zip","downloaded only new native zip");
                await hub.Diagnose(ctx);
                Check(ctx.Library.Rows("mods").Single(m=>m.Str("id")==sample).Str("version")=="1.0.0","update native version");
                await hub.Undo(ctx,sample,Accept);await hub.Diagnose(ctx);
                Check(Hash(path)==original&&!ctx.Library.Rows("mods").Single(m=>m.Str("id")==sample).Flag("enabled"),"original ZIP and disabled state restored");
                states.Add(hub.View(ctx));
            }else if(mode=="--catalog-preview"){
                await hub.Diagnose(ctx);
                await source.Load(Mock,Progress,ct);
                states.Add(hub.View(ctx));
                var selected=source.Index!.Mods.Select(m=>m.Id).ToArray();
                await hub.Install(ctx,selected,(t,d,b)=>{prompts.Add(t+"\n"+d);return Task.FromResult(-1);},Progress,()=>throw new IOException("unexpected commit"),ct);
                Check(prompts.Count==1,"signed packages + cancel");
            }else{
                await source.Load(Path.Combine(inputs,"v1","assets"),Progress,ct);
                Check(source.Index!.Schema==1&&source.Index.Mods.Single().Kind=="paired","v1 offline");
                await hub.Diagnose(ctx);
                await hub.Install(ctx,[fc],(t,d,b)=>Task.FromResult(-1),Progress,()=>throw new IOException("cancel failed"),ct);
                Check(!File.Exists(ctx.At("Mod/wop.fc.zip")),"preflight cancelled without write");
                await source.Load(null,Progress,ct);
                Check(source.Index!.Schema==2&&source.Index.Mods.Length==2,"v2 HTTP simulation");
                var raw=File.ReadAllBytes(Inside(Mock,"catalog.json"));
                var sig=File.ReadAllBytes(Inside(Mock,"catalog.json.sig"));
                await Deny(()=>Task.FromResult(SignedIndex.Verify(CatalogSource.Key,[..raw,32],sig)),"changed signature input");
                await Deny(()=>ctx.Enqueue([zip]),"single install blocked");
                await Deny(()=>ctx.Change("uninstall",["@source:wop.fc.zip"],Accept),"source removal blocked");
                await Deny(()=>ctx.Change("install",[zip+"|wop.fc|abc"],Accept),"single apply blocked");
                hub.SetRule(ctx,sample,"ignore");
                await Deny(()=>hub.Install(ctx,[sample],Accept,Progress,()=>{},ct),"ignored version");
                hub.SetRule(ctx,sample,"ignore");
                states.Add(hub.View(ctx));
                await hub.Install(ctx,[fc,sample],Accept,Progress,()=>{},ct);
                Check(prompts.Count==2,"two explicit confirmations");
                Check(Requests.Count==5 && Requests.Distinct().Count()==5,"catalog and selected files only");
                await hub.Diagnose(ctx);states.Add(hub.View(ctx));
                Check(hub.Pair.Flag("paired")&&hub.Pair.Flag("canRollback"),"paired status and receipt");
                Check(ctx.Library.Rows("mods").Any(x=>x.Str("id")==sample),"native library");
                Check((await ModDiagnostics.Report(ctx,fc)).Contains("原生加载清单"),"mods.explain");
                await Deny(()=>ctx.Change("uninstall",[fc],Accept),"single uninstall blocked");
                hub.SetRule(ctx,sample,"pin");
                await Deny(()=>hub.Undo(ctx,sample,Accept),"locked version");
                hub.SetRule(ctx,sample,"pin");
                await Deny(()=>hub.Install(ctx,[fc],Accept,Progress,()=>{},ct),"no repeat");
                await ctx.Change("disable",[fc],Accept);await hub.Diagnose(ctx);
                Check(!hub.Pair.Flag("enabled")&&!hub.Pair.Flag("active"),"disabled pair");states.Add(hub.View(ctx));
                await ctx.Change("enable",[fc],Accept);await hub.Diagnose(ctx);
                Check(hub.Pair.Flag("enabled")&&hub.Pair.Flag("paired"),"enabled pair");states.Add(hub.View(ctx));
            }
            Atomic(output,new{ok=true,passed,prompts,states,Requests});return 0;
        }catch(Exception e){Atomic(output,new{ok=false,passed,prompts,states,Requests,error=e.ToString()});return 1;}
    }
}
sealed partial class Shell{
    async Task MarketSmoke(OpenWt ctx){
        CatalogLab.Guard(ctx.Root);
        await ctx.Center.Source.Load(Path.Combine(AppContext.BaseDirectory,"assets"),(s,n)=>{},CancellationToken.None);
        await ctx.Center.Diagnose(ctx);
        Display();await Task.Delay(250);
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=center]').click()");
        await Task.Delay(400);await Capture("center");
        if(ctx.Center.Source.PatchLabels.Length!=0){
            const string patchId="groundcrew.patch.demo";
            async Task Click(string key,string image){
                var result=await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=\""+key+"\"]').click();true");
                Require(result=="true","missing UI "+key);
                await Task.Delay(320); await Capture(image);
            }
            await Click("hubAll","ordinary");
            var selected=await web.CoreWebView2.ExecuteScriptAsync("Array.from(hubSelected).join(',')");
            Require(Parse<string>(selected)=="groundcrew.sample","patch mixed with ordinary update action");
            await Click("mods","patch-mods");
            var ok=await web.CoreWebView2.ExecuteScriptAsync("!nativeMods().some(m=>isVersionPatch(m.id)&&matches(m)) && document.querySelector('.patch-shelf')!==null");
            Require(ok=="true","ordinary batch includes a patch");
            await Click("patches","patch-detail");
            await ctx.Center.Install(ctx,[patchId],async(t,d,buttons)=>{
                var reply=Ask(t,d,buttons);
                await Task.Delay(350);await Capture("patch-confirm");
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('dialog[open] button[data-action=\"answer:-1\"]').click()");
                return await reply.WaitAsync(TimeSpan.FromSeconds(5));
            },(s,n)=>{},()=>throw new IOException("smoke commit"),CancellationToken.None,true);
            Display();await Task.Delay(200);
            await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=home]').click()");
            return;
        }
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=\"hubTab:2\"]').click()");
        await Task.Delay(260);await Capture("updates");
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=\"hubTab:0\"]').click();document.querySelector('[data-action=\"hubFocus:0\"]').click()");
        await Task.Delay(260);await Capture("list");
        if(!File.Exists(ctx.At("Mod/wop.fc.zip"))){
            await ctx.Center.Install(ctx,["wop.fc","groundcrew.sample"],async(t,d,buttons)=>{
                var reply=Ask(t,d,buttons);
                await Task.Delay(400);await Capture("preview");
                await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('dialog[open] button[data-action=\"answer:-1\"]').click()");
                return await reply.WaitAsync(TimeSpan.FromSeconds(5));
            },(s,n)=>{},()=>throw new IOException("no commit in smoke"),CancellationToken.None);
            Display();await Task.Delay(220);
        }
        await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('[data-action=home]').click()");
    }
}
#endif
