#if CATALOG_TEST
namespace Wop;
sealed partial class Shell
{
    async Task FeedbackSmoke(OpenWt ctx){
        CatalogLab.Guard(ctx.Root);
        await ctx.Center.Source.Load(Path.Combine(AppContext.BaseDirectory,"assets"),(s,n)=>{},CancellationToken.None);
        ctx.Library["ok"]=true;
        ctx.Library["mods"]=JsonSerializer.SerializeToNode(new[]{
            new {id="groundcrew.sample",name="地勤站原生示例",version="0.9.0",source="groundcrew.sample.zip",description="演示数据",scope="normal",enabled=true,active=true},
            new {id="groundcrew.patch.demo",name="演示补丁",version="0.0.9",source="groundcrew.patch.demo.zip",description="演示数据",scope="normal",enabled=false,active=false}
        });
        state=ctx.Info() with {Root=@"C:\Game\OpenWT"};
        Display();await Task.Delay(400);
        var core=web.CoreWebView2;
        List<string> links=[];
        async Task Click(string action){
            var clicked=await core.ExecuteScriptAsync("document.querySelector('[data-action=\""+action+"\"]').click();true");
            Require(clicked=="true","缺少界面操作 "+action);
            await Task.Delay(300);
        }
        async Task Shot(string image){
            Require(await core.ExecuteScriptAsync("Array.from(document.images).every(i=>i.complete && i.naturalWidth>0) && !document.body.innerText.includes('�')")== "true","图片或文本异常");
            await Capture(image);
        }
        async Task Form(string action,string kind){
            await Click(action);
            Require(feedback.HasValue&&feedback.Value.Draft.Kind==kind,"反馈类别不符");
            links.Add(feedback!.Value.Draft.Form);
            await Shot("form-"+kind);
            await Click("report-copy");
            Require(feedback.HasValue,"复制后丢失预览");
            await Click("report-open");
            Require(!feedback.HasValue,"打开确认后未销毁令牌");
            await core.ExecuteScriptAsync("dlg.close()");
            await Task.Delay(120);
        }
        await Shot("home");
        await Form("report-launcher","launcher");
        await Click("center");await Shot("center");
        await Click("patches");await Shot("patch-card");
        var index=await core.ExecuteScriptAsync("data.open.center.rows.findIndex(r=>r.patch)");
        await Form("report-row:"+index,"patch");
        await Click("mods");await Click("detail:0");await Shot("mod-card");
        await Form("report-local:0","gameplay");
        Require(links[1].Contains("package=groundcrew.patch.demo")&&links[1].Contains("&build=2.63.0.32-"),"补丁预填失败");
        Require(links[2].Contains("package=groundcrew.sample")&&!links[2].Contains("&build"),"模组预填失败");
        Require(links.All(x=>x.StartsWith(FeedbackDraft.Prefix)&&!x.Contains("Game%5C")),"链接异常");
        var bad=FeedbackDraft.Create("patch",state with{Engine="bad?version",BaseVersion="sensitive"},true,"user-data","account/name","x","z",true);
        Require(!bad.Form.Contains("bad")&&!bad.Form.Contains("sensitive")&&bad.Package==null&&bad.Build==null,"敏感字段未过滤");
        try{FeedbackDraft.Create("https://invalid.example",null,false,null,null,null,null,null);throw new IOException("accepted arbitrary URL");}
        catch(InvalidDataException){}
        await Click("home");
        open=null;state=new Installation(@"C:\Game\WOP","0.9.5+","2.61.0.11","本机增强版","已识别",true,false,false,false);
        mods=[new ModInfo("demo.vehicle","示例载具","1.0.0","社区",null,true,true,"demo.zip",null,null,[])];
        Display();await Task.Delay(300);await Shot("wop-home");
        await Click("mods");await Shot("wop-mods");
        await Click("report-wop");Require(feedback?.Draft.Package?.StartsWith("demo.vehicle")==true,"WOP 反馈异常");
        await core.ExecuteScriptAsync("dlg.close()");await Task.Delay(130);
        open=ctx;state=ctx.Info() with {Root=@"C:\Game\OpenWT"};mods.Clear();Display();await Task.Delay(300);
        Atomic(smokeResult!+".reports.json",new{links,noBrowser=true,noClipboard=true});
    }
}
#endif
