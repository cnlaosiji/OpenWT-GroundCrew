// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed partial class OpenWt
{
    internal const string AllTanks="all_tanks";
    internal static string Caption(string scope)=>CI.Equals(scope,AllTanks)?"通用":scope;
    internal Dictionary<string,string> SightUnits()
    {
        var raw=CrewRelease.Bounded(At("data/unit-catalog-263.json"),8<<20);
        Require(Convert.ToHexStringLower(SHA256.HashData(raw))=="349290c8aa42c3264bd0e0ad5cdc5be68766c561ecac0a98afc20d4327da6126",
            "载具目录与 1.0.2 不匹配，无法选择瞄具范围。");
        var units=new Dictionary<string,string>(CI);
        foreach(var (id,unit) in JsonNode.Parse(raw)!["units"]!.AsObject())
            if(unit.Str("shopGroup")=="army" && Regex.IsMatch(id,@"\A[a-zA-Z0-9_+-]{1,128}\z"))
                units.TryAdd(id.ToLowerInvariant(),id);
        return units;
    }

    Dictionary<string,string>? sightNames;
    internal async Task<Dictionary<string,string>> LocalSightUnits()
    {
        if(sightNames!=null)return sightNames;
        var units=await Task.Run(SightUnits);
        try
        {
            var vehicles=Station.Vehicles ?? (await Wop.Station.Run(this,new JsonObject { ["op"]="vehicles" }))["units"]?.AsArray();
            if(vehicles!=null)
                foreach(var v in vehicles)
                {
                    var id=v.Str("id"); var name=Regex.Replace(v.Str("name"),@"[\u200B-\u200F\u2400-\u243F\uE000-\uF8FF]","").Trim();
                    if(units.ContainsKey(id) && name.Length is >0 and <140 && !CI.Equals(id,name))units[id]=name;
                }
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException) { /* verified IDs remain selectable */ }

        return sightNames=units;
    }
    string LocalScope(string scope)
    {
        var name=sightNames?.GetValueOrDefault(scope);
        return string.IsNullOrEmpty(name)||CI.Equals(name,scope)?Caption(scope):name+" ("+scope+")";
    }

    static bool NeedsScope(string file,JsonObject scan) => scan.Str("code")=="scope_required" ||
        scan.Flag("requiresScope") || scan.Rows("sights").Any(x=>x.Flag("explicit") && !CI.Equals(x.Str("originalScope"),AllTanks));
    internal sealed record SightGroup(string File,int Count,string Scopes,int Missing,int Unknown,bool HasFilters);
    internal SightGroup[] PendingSights { get; private set; }=[];
    SightGroup Describe(string path,JsonObject report)
    {
        var rows=report.Rows("sights").ToArray();
        int missing=rows.Count(x=>x.Flag("defaulted"));
        int unknown=report["unknownCount"]?.GetValue<int>()??0;
        var original=rows.Where(x=>x.Flag("explicit")).GroupBy(x=>x.Str("scope"),CI)
            .Select(g=>LocalScope(g.Key)+" × "+g.Count()).ToList();
        if(missing>unknown)original.Add("未指定（默认通用） × "+(missing-unknown));
        if(unknown>0)original.Add("无法识别 × "+unknown);
        return new(Path.GetFileName(path),rows.Length,string.Join("、",original),missing,unknown,report.Flag("hasFilters"));
    }

    public async Task<bool> EnqueueSights(string[] paths,Func<string[],Task<string?>> choose,CancellationToken ct,DropPlan? resolved=null,Action<string>? progress=null)
    {
        Require(Fixes.Supported(this),"自定义瞄具需要 OpenWT 1.0.2。");
        var plan=resolved??await Task.Run(()=>DropPlan.Resolve(paths),ct);
        Require(plan.Page=="live","请选择普通资源 ZIP 或瞄具 BLK 文件。");
        var inputs=paths;
        paths=plan.Resources??inputs;
        CheckBatch(paths.Length);
        var pending=new List<string>();
        var previews=new Dictionary<string,JsonObject>(CI);
        bool ask=false;
        foreach(var file in paths)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke($"识别资源 {previews.Count+1} / {paths.Length}");
            using var guard=File.OpenRead(file);
            bool wtx=plan.WtxData.Contains(file,CI);
            var scan=await Task.Run(()=>ReadPackage(false,file,ct,wtx?["--wtx-data"]:[]),ct);
            scan["fromWtx"]=wtx;

            bool pick=NeedsScope(file,scan);
            if(!scan.Flag("ok") && scan.Str("code")!="scope_required")
                throw new InvalidDataException(Path.GetFileName(file)+"："+scan.Str("reason"));
            if(scan.Str("code")=="scope_required")pending.Add(file);
            ask|=pick;
            var hash=Convert.ToHexStringLower(await SHA256.HashDataAsync(guard,ct));
            Require(!scan.Flag("ok") || scan.Str("sourceSha256")==hash,"文件发生变化，请重新选择。");
            scan["sourceSha256"]=hash; previews.Add(file,scan);
        }
        if(ask)await LocalSightUnits();
        string scope="auto";
        if(ask)
        {
            var sights=paths.Where(p=>previews[p].Str("kind")=="sight").ToArray();
            PendingSights=sights.Select(path=>Describe(path,previews[path])).ToArray();
            string? selection;
            try{selection=await choose(PendingSights.Select(x=>x.File).ToArray());}
            finally{PendingSights=[];}
            if(selection==null)return false;
            bool overwrite=selection.StartsWith("override:",StringComparison.Ordinal);
            var target=overwrite?selection[9..]:selection;
            if(overwrite)pending=sights.ToList();
            Require(((overwrite||pending.Count>0)&&(target==AllTanks || sightNames!.ContainsKey(target))) || (!overwrite&&target=="auto"&&pending.Count==0),
                "请选择通用范围或有效的陆战载具。");
            scope=selection.ToLowerInvariant();
        }
        ct.ThrowIfCancellationRequested();
        Available();
        await StageLive(paths,ct,previews,pending,scope,inputs,progress);
        return true;
    }
}

sealed partial class Shell
{
    async Task<string?> AskScope(OpenWt ctx,string[] inputs)
    {
        Progress("读取陆战载具目录");
        var units=await ctx.LocalSightUnits();
        Require(ctx==open,"游戏目录发生变化，请重新添加。");
        ctx.Available();
        var choices=units.OrderBy(x=>x.Value).Select(x=>new{id=x.Key,name=x.Value}).ToArray();
        question=Guid.NewGuid().ToString("N");
        prompt=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var groups=ctx.PendingSights;
            bool hasMissing=groups.Any(g=>g.Unknown>0),hasExplicit=groups.Any(g=>g.Count>g.Missing);
            Send(new{type="sight-scope",question,inputs,choices,groups,hasMissing,hasExplicit});
            int index=await prompt.Task;
            Require(index>=-1&&index<=2*choices.Length+2,"范围选择已失效，请重新添加。");
            if(index<0)return null;
            Progress("整理瞄具并核对安装队列");
            if(index==choices.Length+1){Require(!hasMissing,"请补齐未指定的范围。");return "auto";}
            bool overwrite=index>=choices.Length+2;
            Require(overwrite?hasExplicit:hasMissing,"请重新选择瞄具范围。");
            if(overwrite)index-=choices.Length+2;
            return (overwrite?"override:":"")+(index==0?OpenWt.AllTanks:choices[index-1].id);
        }
        finally{prompt=null;question="";}
    }
}
