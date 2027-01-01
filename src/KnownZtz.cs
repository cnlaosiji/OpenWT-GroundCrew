// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Data import for one exact archive. No installer search, extraction or execution.
static class KnownZtz
{
    const string Archive="c888b36d63ee010b16465208af44fd78ee24e57541edcf363955c098c04d1d89";
    const string Installer="3a8f0ec521557c758edf87c520ee18c50733686f2f62662652fc020b2a68087a";
    public const string Payload="473468ddb7689b4a376252fa2da87309cb6b107ff65535b0b7c231c1fa649bb7";
    public const string Entry="ZTZ20-OpenWT263-R1/ZTZ20-Setup.exe";
    public const string Guide="请在模组管理点击「整理载具 ZIP」，选择 ZTZ20 原始压缩包。";
    const string Invalid="ZTZ20 文件与已核验的 R1 原包不符，请重新获取原包。";
    public static byte[] Read(Stream stream)
    {
        Require(stream.Length==6633714,Invalid);
        stream.Position=0;
        Require(Convert.ToHexStringLower(SHA256.HashData(stream))==Archive,Invalid);
        stream.Position=0;
        using var outer=new ZipArchive(stream,ZipArchiveMode.Read,true);
        var member=outer.GetEntry(Entry);
        Require(member?.Length==6673408 && outer.Entries.Count==3,Invalid);
        var bytes=new byte[6673408];
        using(var reader=member!.Open())
        {
            reader.ReadExactly(bytes);
            Require(reader.ReadByte()==-1,Invalid);
        }
        Require(Convert.ToHexStringLower(SHA256.HashData(bytes))==Installer,Invalid);
        var zip=bytes[7940..6665379];
        Require(Convert.ToHexStringLower(SHA256.HashData(zip))==Payload,Invalid);
        using var data=new ZipArchive(new MemoryStream(zip,false));
        string[] expected=["assets/ztz20.dxp.bin","assets/ztz20.grp","mod.json","native/weapons/ztz20_140mm.blk",
            "native/weapons/ztz20_atgm.blk","native/ztz20.blk","vehicles.json"];
        Require(data.Entries.Select(e=>e.FullName).SequenceEqual(expected),Invalid);
        using var manifest=data.GetEntry("mod.json")!.Open();
        var doc=JsonNode.Parse(manifest);
        Require(doc.Str("id")=="ztz20" && doc.Str("apiVersion")=="2",Invalid);
        return zip;
    }
}
sealed partial class OpenWt
{
    async Task<string> ReadZtz(string source,Func<string,string,string[],Task<int>> ask,CancellationToken ct)
    {
        using var original=File.OpenRead(source);
        byte[] zip=await Task.Run(()=>KnownZtz.Read(original),ct);
        Require(!Center.IsPatch("ztz20") && !Center.Locked("ztz20") && live.Count<24 &&
            live.Values.Sum(x=>x.Pin.Length)+zip.Length<=1024L<<20,"模组已锁定或队列已满，请先检查下载中心和安装队列。");
        if(await ask("导入 ZTZ-20 载具数据","已核对 R1 原包和内层 7 个文件。\n仅导入载具数据，不运行安装器，不提供该安装器的备份功能。\n保留原包，安装前还会再次确认。",["加入安装队列"])!=0)return "已取消";
        ct.ThrowIfCancellationRequested();Available();
        var dir=Directory.CreateTempSubdirectory("gc-ztz-").FullName;
        FileStream? pin=null;
        try
        {
            var target=Inside(dir,"ztz20.zip");
            using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await output.WriteAsync(zip,ct);
            pin=File.OpenRead(target);
            Require(Convert.ToHexStringLower(await SHA256.HashDataAsync(pin,ct))==KnownZtz.Payload,"临时副本校验失败。");
            await Register([new(dir,"ztz20","载具",Path.GetFileName(source),"Mod/ztz20.zip",7,KnownZtz.Payload,pin)],ct);
            return "ZTZ-20 载具数据已加入队列。";
        }
        catch {pin?.Dispose();Clean(dir,"ztz20");throw;}
    }
}
