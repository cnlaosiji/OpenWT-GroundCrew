// SPDX-License-Identifier: GPL-3.0-only
using System.Text;
using System.Text.Json;
using System.Security.Cryptography;
namespace Wop;

internal static class FeedFiles
{
    static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidDataException(why);
    }

    static byte[] Envelope(byte[] body, byte[] signature)
    {
        Require(signature.Length == 88,"需要 88 字节标准 Base64 签名，无换行");
        return JsonSerializer.SerializeToUtf8Bytes(new {payload=Convert.ToBase64String(body),signature=Encoding.ASCII.GetString(signature)});
    }

    internal static byte[] Notice(long id,string title,string body,long previous)
    {
        var raw=JsonSerializer.SerializeToUtf8Bytes(new {schema=1,product="OpenWT-GroundCrew",kind="announcement",id,title,body});
        Require(CrewFeeds.NoticePayload(raw).Id>previous,"编号必须高于上次发布值");
        return raw;
    }

    internal static byte[] Wrap(byte[] body,byte[] signature,long previous)
    {
        byte[] bytes=Envelope(body,signature);
        Require(CrewFeeds.ParseNotice(bytes).Id>previous,"重复、旧编号或无效公告");
        return bytes;
    }

    internal static byte[] Resource(string url)
    {
        var raw=JsonSerializer.SerializeToUtf8Bytes(new {schema=1,product="OpenWT-GroundCrew",kind="openwt-resources",provider="quark",url});
        CrewFeeds.ResourcePayload(raw);
        return raw;
    }

    internal static byte[] WrapResource(byte[] body,byte[] signature)
    {
        var data=Envelope(body,signature);
        CrewFeeds.ParseResources(data);
        return data;
    }

    internal static byte[] Beta(string version,string exe,string notes)
    {
        if (version.Length>17 || version.Split('.').Length!=3 ||
            !version.Split('.').All(p=>ushort.TryParse(p,out var value) && value<65535 && value.ToString()==p) ||
            version=="0.0.0") throw new InvalidDataException("无效版本号");
        using var stream=File.OpenRead(exe);
        Require(stream.Length is >0 and <=268435456 && notes.Length<=16000,"附件或说明超限");
        string url=CrewRelease.Repo+"/releases/download/beta-v"+version+"/OpenWTLauncher.exe";
        string sha256=Convert.ToHexStringLower(SHA256.HashData(stream));
        var item=new CrewRelease("beta",version,url,stream.Length,sha256,notes);
        item.VerifyProduct(exe);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new {schema=1,product="OpenWT-GroundCrew",channel="beta",version,url,size=stream.Length,sha256,notes});
        Require(bytes.Length<=65536,"清单超限");
        return bytes;
    }

    static long Previous(string path) => path=="first" ? 0 : CrewFeeds.ParseNotice(CrewRelease.Bounded(path,32768)).Id;
    static void Save(string path,byte[] bytes)
    {
        using var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        f.Write(bytes);
        Console.Error.WriteLine($"{bytes.Length} bytes SHA256 {Convert.ToHexStringLower(SHA256.HashData(bytes))}");
    }

    internal static void Run(string[] args)
    {
        switch(args)
        {
            case ["notice",var previous,var number,var title,var textFile,var output]:
                var text=new UTF8Encoding(false,true).GetString(CrewRelease.Bounded(textFile,8192)).Replace("\r\n","\n").TrimEnd('\n');
                Require(long.TryParse(number,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out var id),"无效公告编号");
                Save(output,Notice(id,title,text,Previous(previous)));
                break;
            case ["wrap",var old,var body,var sig,var dest]:
                Save(dest,Wrap(CrewRelease.Bounded(body,24576),CrewRelease.Bounded(sig,88),Previous(old)));
                break;
            case ["verify",var last,var envelope]:
                var current=CrewFeeds.ParseNotice(CrewRelease.Bounded(envelope,32768));
                Require(current.Id>Previous(last),"公告回退或重复");
                Console.Error.WriteLine($"OK announcement id={current.Id}");
                break;
            case ["resource",var url,var filename]:
                Save(filename,Resource(url));
                break;
            case ["wrap-resource",var source,var signature,var file]:
                Save(file,WrapResource(CrewRelease.Bounded(source,8192),CrewRelease.Bounded(signature,88)));
                break;
            case ["verify-resource",var resource]:
                CrewFeeds.ParseResources(CrewRelease.Bounded(resource,8192));
                Console.Error.WriteLine("OK openwt-resources");
                break;
            case ["beta",var version,var path,var noteFile,var betaOutput]:
                var notes=new UTF8Encoding(false,true).GetString(CrewRelease.Bounded(noteFile,65536)).Replace("\r\n","\n").TrimEnd('\n');
                Save(betaOutput,Beta(version,path,notes));
                break;
            case ["verify-beta",var manifest,var detached,var exe]:
                var release=CrewRelease.Verify(CrewUpdate.Key,CrewRelease.Bounded(manifest,65536),CrewRelease.Bounded(detached,90),"beta","0.0.0");
                release.VerifyProduct(exe);
                using(var stream=File.OpenRead(exe)) release.VerifyAsset(stream,"0.0.0");
                Console.Error.WriteLine($"OK beta-v{release.Version}");
                break;
            default:throw new InvalidDataException("见发布说明。此工具不能签名或上传。");
        }
    }
}
