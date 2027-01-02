// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class OpenWt
{
    // No installation until all parts have been reviewed and the player submits the queue.
    internal async Task<string> EnqueueMixed(string[] paths,DropPlan batch,Func<string,string,string[],Task<int>> ask,
        Func<string[],Task<string?>> scope,Action<string> progress,CancellationToken ct)
    {
        var before=Queue.ToArray();
        var committed=false;
        try{
            CheckBatch(batch.WrappedBatch.Length);
            foreach(var path in batch.WrappedBatch){
                ct.ThrowIfCancellationRequested();
                using var pin=File.OpenRead(path);
                var selected=await Task.Run(()=>DropPlan.Resolve([path]),ct);
                Require(selected.WrappedVehicle||selected.Page=="ztz","载具包已变化，请重新选择。");
                var start=Queue.Count;
                if(await EnqueueVehicle(path,ask,ct)=="已取消")return "已取消整批添加，原队列不变。";
                Require(Queue.Count==start+1&&Queue[^1].Str("liveKind")=="载具","载具预检未通过，未加入本批文件。");
            }
            var remaining=paths.Except(batch.WrappedBatch,CI).ToArray();
            if(remaining.Length>0){
                var plan=await Task.Run(()=>DropPlan.Resolve(remaining),ct);
                Available();
                Require(plan.Page is "live" or "queue" && plan.WrappedBatch.Length==0&&!plan.WrappedVehicle,"包类型已变化，请重新选择。");
                if(plan.Page=="live"){
                    if(!await EnqueueSights(remaining,scope,ct,plan,progress))return "已取消整批添加，原队列不变。";
                }else await Enqueue(remaining,true);
            }
            ct.ThrowIfCancellationRequested();
            Available();
            committed=true;
            return $"已添加 {Queue.Count-before.Length} 个模组，确认后再安装。";
        }finally{
            if(!committed){Queue.Clear();Queue.AddRange(before);TrimLive();}
        }
    }
    public async Task<string> EnqueueVehicle(string path, Func<string,string,string[],Task<int>> ask, CancellationToken ct)
    {
        Require(Fixes.Supported(this),"载具整理需要 OpenWT 1.0.2。");
        Available();
        Require(CI.Equals(Path.GetExtension(path),".zip") && !DropPlan.FireCandidate(path),"请选择普通载具 ZIP。");
        var plan=await Task.Run(()=>DropPlan.Resolve([path]),ct);
        if(plan.Page=="ztz")return await ReadZtz(path,ask,ct);
        Require(plan.Page is "queue" or "live","这个文件有专用入口，请直接拖入窗口。");
        using var source=File.OpenRead(path);
        if(plan.Page=="queue")
        {
            using var archive=new ZipArchive(source,ZipArchiveMode.Read,true);
            if(archive.GetEntry("mod.json")!=null &&
                (source.Length>256L*1024*1024 || archive.Entries.Sum(e=>Math.Min(e.Length,268435457L))>256L*1024*1024))
                return "已找到原生清单。请直接拖入原包，或点击「添加模组」，无需整理。";
        }
        source.Position=0;
        var preview=await Task.Run(()=>ReadPackage(true,path,ct),ct);
        if(preview.Str("status")=="passthrough")
        {
            if(preview.Str("route")=="native" && plan.Page=="queue")
            {
                await Enqueue([path],true);
                TrimLive();
                return "原包无需整理，已加入安装队列。";
            }
            throw new InvalidDataException(preview.Str("route")=="live"?"这是 WT Live 资源，请直接拖入窗口。":preview.Str("reason"));
        }
        Require(preview.Flag("ok") && preview.Str("status")=="preview" && preview.Str("kind")=="vehicle",preview.Str("reason"));
        string id=preview.Str("id"),hash=preview.Str("sourceSha256");
        Require(Regex.IsMatch(id,@"\A[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*\z") && !PairBridge.Protected(id) &&
            !FirstTest.Protected(id) && !Center.IsPatch(id) && !Center.Locked(id),"该模组受保护或已锁定，不能整理。");
        Require(hash==Convert.ToHexStringLower(await SHA256.HashDataAsync(source,ct)),"原包已变化，请重新选择。");
        Require(live.Count<24,"请先清理安装队列。");
        var files=preview.Rows("files").ToArray();
        var changes=preview["changes"]!.AsArray();
        Require(changes.Count>0 && files.Length>0,"没有可整理的文件。");
        var details=Path.GetFileName(path)+" · "+id+"\n"+string.Join("\n",changes.Select(x=>"• "+x))+
            "\n只生成临时副本，保留原包。安装前还会检查依赖并再次确认。";
        if(await ask("整理载具 ZIP",details,["生成副本并加入队列"])!=0)return "已取消";
        ct.ThrowIfCancellationRequested();
        Available();
        string dir=Path.Combine(Path.GetTempPath(),"gc-vehicle-"+Guid.NewGuid().ToString("N"));
        FileStream? pin=null;
        var staged=new List<LiveZip>();
        try
        {
            var result=await Task.Run(()=>ReadPackage(true,path,ct,"--out",dir,"--expect-sha256",hash),ct);
            Require(result.Flag("ok"),result.Str("reason"));
            var zip=Inside(dir,id+".zip");
            Require(result.Str("status")=="converted"&&CI.Equals(zip,result.Str("zip"))&&result.Str("id")==id&&
                result.Str("sourceSha256")==hash && new[]{"vehicleIds","changes","files","apiVersion","kind"}.All(k=>JsonNode.DeepEquals(preview[k],result[k])),"整理结果与预览不一致。");
            pin=File.OpenRead(zip);
            Require(pin.Length+live.Values.Sum(x=>x.Pin.Length)<=1024L<<20,"临时队列超过 1 GB，请分批安装。");
            string digest=Convert.ToHexStringLower(await SHA256.HashDataAsync(pin,ct));
            Require(digest==result.Str("sha256"),"载具副本摘要不一致。");
            using(var archive=new ZipArchive(pin,ZipArchiveMode.Read,true))
            {
                Require(archive.Entries.Count==files.Length,"载具文件数变化。");
                foreach(var row in files)
                {
                    var file=archive.GetEntry(row.Str("path"))??throw new InvalidDataException("载具文件缺失。");
                    using var stream=file.Open();
                    Require(Convert.ToHexStringLower(await SHA256.HashDataAsync(stream,ct))==row.Str("sha256"),"载具文件校验失败。");
                }
            }
            staged.Add(new(dir,id,"载具",Path.GetFileName(path),"Mod/"+id+".zip",files.Length,digest,pin));
            await Register(staged,ct);
            return "已整理并加入安装队列。";
        }
        catch {pin?.Dispose();Clean(dir,id);throw;}
    }
}
