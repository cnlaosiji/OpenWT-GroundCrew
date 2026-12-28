using Wop;
using System.Text;
using System.Text.Json;

try{
    if(args is not [var publicKey,var folder,var buildId])
        throw new ArgumentException("GroundCrewCatalogVerify test-public.pem assets buildId");
    string Local(string file){
        var path=Path.Combine(folder,file);
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("拒绝链接文件");
        return path;
    }
    var index=SignedIndex.Verify(Encoding.UTF8.GetString(CrewRelease.Bounded(publicKey,4096)),
        CrewRelease.Bounded(Local("catalog.json"),CrewRelease.MaxJson),CrewRelease.Bounded(Local("catalog.json.sig"),90));
    foreach(var m in index.Mods){
        if(m.BuildId!=buildId)throw new InvalidDataException("构建不匹配 "+m.Id);
        foreach(var f in m.Assets())SignedIndex.VerifyFile(Local(f.File),f);
        SignedIndex.Inspect(Local(m.Mod.File),m);
    }
    Console.WriteLine(JsonSerializer.Serialize(new{ok=true,schema=index.Schema,verified=index.Mods.Select(m=>new{m.Id,m.Version,m.Kind,files=m.Assets().Count()})}));
    return 0;
}catch(Exception ex){
    Console.Error.WriteLine(JsonSerializer.Serialize(new{ok=false,error=ex.Message}));return 1;
}
