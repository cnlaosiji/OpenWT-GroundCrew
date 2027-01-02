// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class OpenWt
{
    const string ConverterHash="aeacc3842f184dc4b762ae7edaaa07f031319b8d7d42410b539e778d4a90b0e1";
    sealed record LiveZip(string DirectoryName, string Id, string Label, string Original,
        string Destination, int Count, string Digest, FileStream Pin) : IDisposable
    {
        public string FileName => Pin.Name;
        public string Scope {get;init;}="";
        public string[] Warnings {get;init;}=[];
        public string Protocol {get;init;}="";
        public string Summary => (Protocol==""?"":Protocol+"\n")+(Scope==""?"":"瞄具范围："+Scope+"\n")+string.Join("",Warnings.Select(x=>"提示："+x+"\n"))+$"{Label} · {Original}（{Count} 个文件）\n游戏内位置：{Destination}";
        public void Dispose()
        {
            Pin.Dispose();
            Clean(DirectoryName,Id);
        }
    }
    readonly Dictionary<string,LiveZip> live = new(CI);
    static void Clean(string dir,string id)
    {
        try
        {
            Plain(dir);
            if(id!="") File.Delete(Inside(dir,id+".zip"));
            File.Delete(Inside(dir,"preview.json"));
            Directory.Delete(dir,false);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException) {}
    }
    public void TrimLive(bool all=false)
    {
        foreach(var pair in live.ToArray())
            if(all || !Queue.Any(q=>q.Str("target")==pair.Key))
            {
                live.Remove(pair.Key);pair.Value.Dispose();
            }
    }
    const string VehicleHash="ea2eaa0dcd067a492c0053b9a881ff5bbbb1790b51b4e96c25673aeb5c6dcd99";
    async Task<JsonObject> ReadPackage(bool vehicle,string source,CancellationToken ct,params string[] extra)
    {
        var info=new ProcessStartInfo(At("runtime/python/python.exe")) {
            WorkingDirectory=Root,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        using var payload=typeof(OpenWt).Assembly.GetManifestResourceStream(vehicle?"vehicle_compat.py":"convert.py")!;
        Require(Convert.ToHexStringLower(SHA256.HashData(payload))==(vehicle?VehicleHash:ConverterHash),"资源转换器校验失败。");
        payload.Position=0;
        foreach(var arg in new[]{"-I","-B","-X","utf8","-","--input",source}.Concat(extra))
            info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("无法启动资源转换器。");
        var output=process.StandardOutput.ReadToEndAsync();
        var errors=process.StandardError.ReadToEndAsync();
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            await payload.CopyToAsync(process.StandardInput.BaseStream,deadline.Token);
            process.StandardInput.BaseStream.Close();
            await process.WaitForExitAsync(deadline.Token);
        }
        catch
        {
            if(!process.HasExited){process.Kill();await process.WaitForExitAsync();}
            throw;
        }
        string text=await output; await errors;
        Require(text.Length is >0 and <2097152,"资源识别失败，请使用完整的 OpenWT 1.0.2 环境。");
        var result=Parse<JsonObject>(text);
        Require(process.ExitCode==(result.Flag("ok")?0:result.Str("status")=="passthrough"?3:2),"转换器返回异常。");
        return result;
    }
    async Task<LiveZip> ConvertLive(string source,CancellationToken ct,string scope,JsonObject? preview)
    {
        using var original=File.OpenRead(source);
        string dir=Path.Combine(Path.GetTempPath(),"gc-live-"+Guid.NewGuid().ToString("N"));
        string id="";
        FileStream? pin=null;
        try
        {
            bool overwrite=scope.StartsWith("override:",StringComparison.Ordinal);
            if(overwrite)scope=scope[9..];
            bool wtx=preview.Flag("fromWtx");
            var flags=new List<string>{"--out",dir};
            if(wtx)flags.Add("--wtx-data");
            if(scope!="auto")flags.AddRange([overwrite?"--override-scope":"--default-scope",scope]);
            var result=await ReadPackage(false,source,ct,flags.ToArray());
            if(!result.Flag("ok") && CI.Equals(Path.GetExtension(source),".blk"))
                throw new InvalidDataException(Path.GetFileName(source)+"："+result.Str("reason"));
            Require(preview==null||!result.Flag("ok")||result.Str("sourceSha256")==preview.Str("sourceSha256"),"来源已变化，请重新添加。");
            if(!result.Flag("ok"))
            {
                var reason=result.Str("reason");
                if(reason.Contains("未知目录"))
                {
                    original.Position=0;
                    using var zip=new ZipArchive(original,ZipArchiveMode.Read,true);
                    var names=zip.Entries.Select(x=>x.FullName).ToArray();
                    if(names.Any(n=>Regex.IsMatch(n,@"(?i)(^|/)(custom_units|units|vehicles|flightmodels|tankmodels)/|\.(grp|dxp\.bin)$")))
                        reason="载具需先移植模型和配置，请使用适配 OpenWT 的载具模组。";
                    else if(names.Length==1 && names[0].EndsWith(".blk",StringComparison.OrdinalIgnoreCase))
                        reason="无法识别单独的 BLK。请保留 UserMissions 或 UserSights 下的原目录。";
                    else reason="请保留资源原目录，并移除脚本、其他类型文件和额外依赖。";
                }
                throw new InvalidDataException(Path.GetFileName(source)+"："+reason);
            }
            Require(wtx==(result.Str("sourceProtocol")=="wtx-schema2-client-data"),"资源协议与预览不一致。");
            string protocol=wtx?"WTX 纯资源 · "+result.Str("sourceModId")+" v"+result.Str("sourceVersion")+" · 按 OpenWT 资源安装，不保留 WTX 加载顺序。":"";
            string kind=result.Str("kind");
            Require(Regex.IsMatch(result.Str("id"),@"\Alive_(skin|mission|sight|sound)_[a-f0-9]{20}\z"),"资源编号无效。");
            id=result.Str("id");
            var file=Inside(dir,id+".zip");
            Require(CI.Equals(file,result.Str("zip")) && result.Str("status")=="converted","转换文件无效。");
            pin=File.OpenRead(file);
            var digest=Convert.ToHexStringLower(await SHA256.HashDataAsync(pin,ct));
            Require(digest==result.Str("sha256") && result.Str("sourceSha256")==Convert.ToHexStringLower(await SHA256.HashDataAsync(original,ct)),"文件已变化，请重新添加。");
            var paths=result.Rows("files").Select(f=>f.Str("path")).ToArray();
            Require(paths.Length>0,"资源为空。");
            if(kind=="sight"){
                Require(overwrite==result.Flag("scopeOverridden"),"瞄具范围覆盖状态不一致。");
                var assigned=result.Rows("sights").ToDictionary(r=>r.Str("path"),StringComparer.Ordinal);
                Require(assigned.Count==paths.Length && paths.All(assigned.ContainsKey),"分划列表和输出路径不一致。");
                // Source order can change when destinations are sorted. Reconcile by original name.
                var inputs=(preview??result).Rows("sights").ToDictionary(r=>r.Str("source"),StringComparer.Ordinal);
                Require(inputs.Count==assigned.Count,"瞄具数量与预览不符。");
                bool filledUnknown=false;
                foreach(var (name,row) in assigned)
                {
                    Require(inputs.Remove(row.Str("source"),out var item),"原分划与预览不符。");
                    var originalScope=item!.Str("originalScope");
                    bool known=item.Flag("explicit"), unknown=item.Flag("unknown");
                    Require(item!["unknown"]!=null && row["unknown"]!=null &&
                        unknown==item.Flag("needsScope") && unknown==row.Flag("unknown") && unknown==row.Flag("needsScope") &&
                        known==row.Flag("explicit") && known==(originalScope.Length>0) && !(known&&unknown) &&
                        originalScope==row.Str("originalScope") && overwrite==row.Flag("overridden") &&
                        row.Flag("defaulted")==(!overwrite&&!known),"瞄具原范围与预览不一致。");
                    string expected=overwrite||unknown ? scope : known ? originalScope : AllTanks;
                    Require(expected!="auto" && row.Str("scope")==expected &&
                        name.StartsWith("UserSights/"+expected+"/",StringComparison.Ordinal),
                        "分划的安装范围与选择不符，已停止添加。");
                    filledUnknown|=unknown;
                }
                Require(overwrite || scope=="auto" || filledUnknown,"未找到需要补选范围的分划，请重新选择。");
                var groups=new Dictionary<string,int>(CI);
                var destinations=new List<string>();
                foreach(var path in paths){
                    Relative(path);
                    var p=path.Split('/');
                    Require(p.Length==3 && p[0]=="UserSights" && p[2].EndsWith(".blk",StringComparison.OrdinalIgnoreCase) &&
                        (p[1]==AllTanks || sightNames==null || sightNames.ContainsKey(p[1])),"瞄具范围与所选范围不一致，请拆分后导入。");
                    groups[p[1]]=groups.GetValueOrDefault(p[1])+1;
                    destinations.Add("client/UserSights/"+p[1]+"/mod_"+id+"_"+p[2]);
                }
                Require(paths.Length==result["sightCount"]?.GetValue<int>(),"瞄具数量不一致。");
                string summary=string.Join("、",groups.Select(kv=>LocalScope(kv.Key)+" × "+kv.Value));
                return new(dir,id,"瞄具",Path.GetFileName(source),string.Join("\n",destinations),paths.Length,digest,pin){
                    Protocol=protocol,Scope=preview!=null&&scope!="auto"?Describe(source,preview).Scopes+" → "+summary:summary,
                    Warnings=(result["warnings"] as JsonArray)?.Select(n=>n?.ToString()??"").ToArray()??[]
                };
            }
            var parts=paths[0].Split('/');
            (string label,string destination)=kind switch {
                "skin"=>("涂装",$"UserSkins/mod_{id}_{parts[1]}/"),

                "mission"=>("任务",$"UserMissions/mod_{id}_{parts[1]}"),
                "sound"=>("音效","sound/mod/"+(paths.Length==1?parts[^1]:"")),
                _=>throw new InvalidDataException("未知资源类型。")
            };
            return new(dir,id,label,Path.GetFileName(source),"client/"+destination,paths.Length,digest,pin){Protocol=protocol};
        }
        catch {pin?.Dispose();Clean(dir,id);throw;}
    }
    public Task EnqueueLive(string[] paths,CancellationToken token)=>StageLive(paths,token,new(CI),[],"auto");
    const int ResourceLimit=48;
    void CheckBatch(int count)=>Require(count>0&&count+live.Count<=ResourceLimit,
        $"资源暂存最多 {ResourceLimit} 项，已暂存 {live.Count} 项。请分批安装。");
    async Task StageLive(string[] paths,CancellationToken token,Dictionary<string,JsonObject> hashes,List<string> pending,string scope,string[]? inputs=null,Action<string>? progress=null)
    {
        Require(Fixes.Supported(this),"WT Live 资源需要 OpenWT 1.0.2。");
        CheckBatch(paths.Length);
        var staged=new List<LiveZip>();

        try
        {
            foreach(var path in paths)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke($"整理资源 {staged.Count+1} / {paths.Length}");
                Require(new DriveInfo(Path.GetPathRoot(Path.GetTempPath())!).AvailableFreeSpace>=(300L<<20),"临时目录空间不足，请先腾出 300 MB。");
                var item=await Task.Run(()=>ConvertLive(path,token,pending.Contains(path,CI)?scope:"auto",hashes.GetValueOrDefault(path)),token);
                staged.Add(item);
                var duplicate=staged.Take(staged.Count-1).Concat(live.Values).FirstOrDefault(x=>CI.Equals(x.Id,item.Id));
                Require(duplicate==null,$"资源重复：{duplicate?.Original} 和 {item.Original}。请移除其中一项。");
                Require(staged.Sum(x=>x.Pin.Length)+live.Values.Sum(x=>x.Pin.Length)<=1024L<<20,"暂存超过 1 GB，请分批安装。");
            }
            token.ThrowIfCancellationRequested();
            var mapped=paths.Select((p,i)=>(p,i)).ToDictionary(x=>x.p,x=>staged[x.i].FileName,CI);
            progress?.Invoke("核对整批模组与依赖");
            await Register(staged,token,(inputs??paths).Select(p=>mapped.GetValueOrDefault(p,p)).ToArray());
        }
        finally {foreach(var item in staged)item.Dispose();}
    }
    async Task Register(List<LiveZip> staged,CancellationToken token,string[]? inputs=null)
    {
        var prior=Queue.ToArray();
        try
        {
            await Enqueue(inputs??staged.Select(x=>x.FileName).ToArray(),true);
            var entries=new Dictionary<string,LiveZip>(CI);
            foreach(var x in staged)
            {
                var row=Queue.SingleOrDefault(q=>q.Str("id")==x.Id&&CI.Equals(q.Str("source"),x.FileName));
                Require(row!=null && row.Str("target")!="" && !live.ContainsKey(row.Str("target")),"原生预检未识别资源，或资源已在队列中。");
                if(x.Protocol!="")row!["protocol"]=x.Protocol;
                row!["liveKind"]=x.Label;row["livePath"]=x.Destination;row["liveFile"]=x.Original;row["liveCount"]=x.Count;
                if(x.Scope!=""){
                    row["sightScope"]=x.Scope;
                    row["sightWarnings"]=JsonSerializer.SerializeToNode(x.Warnings);
                }
                if(x.Scope!="" && x.Count>1) row["name"]=Path.GetFileNameWithoutExtension(x.Original)+" · "+x.Count+" 个瞄具";
                entries.Add(row.Str("target"),x);
            }
            token.ThrowIfCancellationRequested();
            foreach(var entry in entries) live.Add(entry.Key,entry.Value);
            staged.Clear();
            TrimLive();
        }
        catch {Queue.Clear();Queue.AddRange(prior);throw;}

    }
    async Task<string?> LivePreview(string op,string[] targets)
    {
        if(op!="install")return null;
        var details=new List<string>();
        foreach(string target in targets)
        {
            if(!live.TryGetValue(target,out var item)){details.Add(target.Split('|')[0]);continue;}
            Plain(item.DirectoryName);Plain(item.FileName);
            using var input=File.OpenRead(item.FileName);
            Require(Convert.ToHexStringLower(await SHA256.HashDataAsync(input))==item.Digest,"临时资源已变化，请移除后重新添加。");
            details.Add(item.Summary);
        }
        return targets.Any(live.ContainsKey)?string.Join("\n\n",details):null;
    }
}
