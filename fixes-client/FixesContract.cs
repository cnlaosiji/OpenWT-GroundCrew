// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Collections.Generic;

namespace GroundCrew.Publisher;

// Frozen data contract. The client entry point has no caller-selected production pin.
public static class FixesContract
{
    public const string Id="groundcrew.fixes.v1_0_2", Target="0.1.1", Game="1.0.2", Build="2.63.0.32-9501ac2dfa2269b3";
    public const string ProductionPin="718c333a968c67763d0a480ef203045b8ca676d2a374673780dd5a82de5660d0";
    public const string ReleaseRoot="https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/download/"+Id+"-v", BaseUrl=ReleaseRoot+Target+"/";
    public const string Index="fixes-catalog.json", Zip=Id+".zip", IndexUrl=BaseUrl+Index;
    public const string ZipHash="3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3";
    public const string RawHash="afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e";
    public const int ZipSize=32132;
    internal const DSASignatureFormat P1363=DSASignatureFormat.IeeeP1363FixedFieldConcatenation;
    internal static readonly UTF8Encoding Text=new(false,true);
    static readonly Dictionary<string,string> Files=new(StringComparer.Ordinal) {
        ["delta.json"]="be53aa6aa210845486e417c6b2976e8c2f797c271f9eb2b45fb01b1e5fbd6b0a",
        ["fixes.json"]="c60dce894e89d516378209301f81959d5d10e65e971163503b45add047652aa7",
        ["FIXES.md"]="9fb9445728052de8cbfe10a08170fcabdbf8d373fa536654c083b7a5be0d3c6a"
    };
    internal static void Check(bool ok,string why) { if(!ok) throw new InvalidDataException(why); }
    internal static string Hash(byte[] raw)=>Convert.ToHexStringLower(SHA256.HashData(raw));
    internal static string Pin(ECDsa key)=>Hash(key.ExportSubjectPublicKeyInfo());
    internal static ECDsa Public(string pem,string pin) {
        var block=PemEncoding.Find(pem);
        Check(pem[block.Label]=="PUBLIC KEY" && pem[block.Location]==pem.Trim(),"需要单一 SPKI 公钥");
        var raw=Convert.FromBase64String(pem[block.Base64Data]);
        var key=ECDsa.Create();
        try {
            key.ImportSubjectPublicKeyInfo(raw,out var length);
            Check(length==raw.Length && key.ExportParameters(false).Curve.Oid.Value=="1.2.840.10045.3.1.7","仅支持 P-256");
            Check(pin==Hash(raw) && Pin(key)==pin,"公钥指纹不匹配");
            return key;
        } catch { key.Dispose();throw; }
    }

public const string ToolVersion="0.6.7";
    internal sealed record Catalog(string Version, string Notes, int Size, string Digest,
        Dictionary<string,string> Members, string[] Includes);
    internal static bool Digest(string? h) => h is {Length:64} && h.All(char.IsAsciiHexDigitLower);
    internal static bool ValidVersion(string v) => Regex.IsMatch(v,
        @"\A(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z") && new Version(v)>=new Version(Target);
    static string S(JsonElement o,string k)=>o.GetProperty(k).GetString()??throw new InvalidDataException(k);
    static void Fields(JsonElement o,params string[] names) =>
        Check(o.EnumerateObject().Select(p=>p.Name).ToHashSet().SetEquals(names),"字段异常");
    static JsonDocument Parse(byte[] data) => JsonDocument.Parse(data,
        new JsonDocumentOptions{ AllowDuplicateProperties=false, MaxDepth=12 });

    internal static Catalog VerifyIndex(byte[] raw,byte[] signature) {
        using var key=Public(Assets.Key,ProductionPin);
        try {
            string encoded=Text.GetString(signature);
            var sig=Convert.FromBase64String(encoded);
            Check(raw.Length is >0 and <=65536 && signature.Length==88 && sig.Length==64 &&
                encoded==Convert.ToBase64String(sig) && key.VerifyData(raw,sig,HashAlgorithmName.SHA256,P1363),"签名校验失败");
        } catch { throw new Refusal("signature"); }
        try {
            using var doc=Parse(raw);
            var d=doc.RootElement;
            Fields(d,"schema","product","id","version","openwtVersion","buildId","category","cumulative","includes","notes","package","members");
            string version=S(d,"version"),notes=S(d,"notes");
            if (!ValidVersion(version)) throw new Refusal("unsupported_version");
            var ids=d.GetProperty("includes").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
            Check(d.GetProperty("schema").GetInt32()==1 && S(d,"product")=="OpenWT-GroundCrew-Fixes" &&
                S(d,"id")==Id && S(d,"openwtVersion")==Game && S(d,"buildId")==Build &&
                S(d,"category")=="版本补丁" && d.GetProperty("cumulative").GetBoolean() &&
                ids.Length is >=2 and <=256 && ids.Contains("GC102-001") && ids.Contains("GC102-002") &&
                ids.Distinct().Count()==ids.Length && ids.All(x=>Regex.IsMatch(x,@"\AGC102-[0-9]{3,5}\z")) &&
                !string.IsNullOrWhiteSpace(notes) && notes.Length<=4096 &&
                !notes.Any(c=>char.IsControl(c) && c is not ('\n' or '\r' or '\t')),"补丁身份或范围不符");
            var p=d.GetProperty("package");
            Fields(p,"file","url","size","sha256");
            int size=p.GetProperty("size").GetInt32();
            string hash=S(p,"sha256");
            Check(size is >0 and <=1048576 && Digest(hash) && S(p,"file")==Zip &&
                S(p,"url")==ReleaseRoot+version+"/"+Zip,"附件地址或摘要不匹配");
            var m=d.GetProperty("members");
            Fields(m,Files.Keys.ToArray());
            var members=Files.Keys.ToDictionary(k=>k,k=>S(m,k));
            Check(members.Values.All(Digest),"文件摘要无效");
            if (version==Target)
                Check(Hash(raw)==RawHash && size==ZipSize && hash==ZipHash &&
                    Files.All(k=>members[k.Key]==k.Value),"内置版摘要不符");
            return new(version,notes,size,hash,members,ids);
        } catch(Refusal) { throw; }
        catch { throw new Refusal("update_tool"); }
    }

    static readonly Dictionary<string,string> Original = new(StringComparer.Ordinal) {
        ["backend/maps.py"]="1176253141628b7f21aa502a40cf68ddcb180cf152548827e67afb8a3444a113",
        ["client/gui.vromfs.bin"]="166354f8b728f57276c1d8fcaff724dcdf20e7755144bf725b7a389525141522",
        ["data/mode-worlds/catalog.json"]="afecba3d35c4483a6a6803cf2ae4dd9d4aa973666b9e9821163036f473a07e31",
        ["core/reactive_gui.py"]="eba415286deee90f909e4fc78cc4e8d3082ba067edebc94e59aac47797bbaa0c",
        ["manifests/client.json"]="af80e61ede8e38ec7c0e6510ea54cec1ecef590b0fdc573133114ee448b6ce15",
        ["manifests/published.json"]="8a17b83ca0632056455f4dabd1dc57e7891f9223256349ed8d7d6adf87d44041",
        ["backend/modifications.py"]="7fbcf145a484b5d4533b0aa36bd077bdd6f84e9745044bc65f8c40fc6e74fc87",
        ["backend/service.py"]="f173895dafe1d520da4d8bea7b6a6717a8fbec97fe5034032baa63717ec5078a",
        ["data/modification-catalog.json"]="3c3a4ca6924fc4190f8c9c2affe95e4ce76b9be9dfa3847c5de74adcba70a0b9",
    };

    static void ValidateDelta(JsonElement d,string version) {
        Fields(d,"before","changes","member","display");
        var original=d.GetProperty("before");
        Fields(original,Original.Keys.ToArray());
        Check(Original.All(p=>S(original,p.Key)==p.Value),"原件不匹配");
        var changes=d.GetProperty("changes");
        Fields(changes,"backend/maps.py","core/reactive_gui.py");
        foreach(var row in changes.EnumerateObject()) {
            var r=row.Value;
            Fields(r,"before","after","edits");
            Check(S(r,"before")==Original[row.Name] && Digest(S(r,"after")),"目标摘要无效");
            int last=0;
            var edits=r.GetProperty("edits");
            Check(edits.GetArrayLength()<=4096,"编辑范围过大");
            foreach(var e in edits.EnumerateArray()) {
                Check(e.GetArrayLength()==3 && e[0].GetInt32()>=last &&
                    e[1].GetInt32()>=e[0].GetInt32() && e[1].GetInt32()<=2097152 &&
                    e[2].GetString() is string s && !s.Contains('\0'),"非法差分");
                last=e[1].GetInt32();
            }
        }
    }

    internal static void VerifyPackage(byte[] raw,Catalog cat) {
        Check(raw.Length==cat.Size && Hash(raw)==cat.Digest,"整包摘要或大小不匹配");
        using var z=new ZipArchive(new MemoryStream(raw,false),ZipArchiveMode.Read);
        Check(z.Entries.Count==3 && z.Entries.Select(e=>e.FullName).ToHashSet().SetEquals(Files.Keys),"ZIP 条目不匹配");
        foreach(var e in z.Entries) {
            Check(e.Length is >0 and <524288 && !e.IsEncrypted &&
                ((e.ExternalAttributes>>28)&15) is 0 or 8 &&
                (e.ExternalAttributes & (int)(FileAttributes.Directory|FileAttributes.ReparsePoint))==0,
                "文件类型或长度不匹配");
            using var input=e.Open();
            byte[] buf=new byte[(int)e.Length];
            input.ReadExactly(buf);
            Check(input.ReadByte()==-1 && Hash(buf)==cat.Members[e.FullName],"ZIP 内文件被修改");
            if(e.FullName=="delta.json") {
                using var doc=Parse(buf);
                ValidateDelta(doc.RootElement,cat.Version);
            } else if(e.FullName=="fixes.json") {
                using var doc=Parse(buf);
                var f=doc.RootElement;
                Check(S(f,"id")==Id && S(f,"version")==cat.Version && S(f,"openwtVersion")==Game &&
                    S(f,"buildId")==Build && S(f,"category")=="版本补丁" && f.GetProperty("cumulative").GetBoolean() &&
                    f.GetProperty("includes").EnumerateArray().Select(x=>x.GetString()).SequenceEqual(cat.Includes),
                    "附件元数据不匹配");
            } else _=Text.GetString(buf);
        }
    }
}
