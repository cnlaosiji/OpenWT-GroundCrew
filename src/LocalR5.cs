// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Local-only grant. No general catalog or update transport accepts this key.
sealed class LocalR5
{
    public const string Version="2.3.0";
    public const string Package="GroundCrew-AI-2.3.0-R5.zip";
    public const string Trust="1c6107bfeadbce9ce8f098fbe47190ff088e399780bd95cc2fcc76f9fd347b59";
    public const string MainSha="f8f3a1907e1c5bab15f5fd4e1a05f1b9238bafdd075055051ecf00b19169e651";
    const string Outer="680b44638da1437ae37afa3ac5b3a3276f950d7c67db757fddc356a0c7303b07";
    const string Bad="请选择完整的 "+Package+" 原包，无需解压。";
    public Offer Item {get;}
    LocalR5(Offer item)=>Item=item;
    static string Sha(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
    internal static bool Current(OpenWt ctx){
        var p=ctx.At("work/groundcrew-wop.fc/installed.json");
        return File.Exists(p)&&Parse<JsonObject>(TextFile(p,8192)).Str("version")==Version;
    }
    internal static LocalR5 Read(string path,PrivateStage stage){
        Require(Path.IsPathFullyQualified(path)&&Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase),Bad);
        for(string? p=path;p!=null;p=Path.GetDirectoryName(p))Plain(p);
        var raw=CrewRelease.Bounded(path,105260);
        Require(raw.Length==105260&&Sha(raw)==Outer,Bad);
        using var zip=new System.IO.Compression.ZipArchive(new MemoryStream(raw,false));
        Require(zip.Entries.Count==4,Bad);
        byte[] Entry(string name,int size){
            var x=zip.Entries.Single(a=>a.FullName==name);
            Require(x.Length==size&&x.CompressedLength==size&&((x.ExternalAttributes>>16)&0xf000)!=0xa000,Bad);
            using var data=x.Open();var b=new byte[size];data.ReadExactly(b);Require(data.ReadByte()==-1,Bad);return b;
        }
        var catalog=Entry("catalog.json",1133);
        Require(Sha(catalog)=="58f59c4c80cb7f1f152fc1f4477e94b39a27294438d82636791063c7e2243d14",Bad);
        var key=Resource("r5.pem");
        Require(Sha(Encoding.UTF8.GetBytes(key))=="45559d0b5174a53099b388bea947b08901b2539b1f689c5390e34ff3857e3113",Bad);
        var index=SignedIndex.Verify(key,catalog,Entry("catalog.json.sig",88));
        var m=index.Mods.Single();
        Require(index.Schema==2&&m.Id==SignedIndex.Fire&&m.Version==Version&&m.BuildId==Standalone.Target&&
            m.Kind=="paired"&&!m.VersionPatch&&m.Mod.Sha256==MainSha&&m.Adapter?.Sha256=="8991eae469fec3cb6289f95682aa1cdbb8150529a8a0bb0d2add993c3704ee34",Bad);
        foreach(var a in m.Assets()){
            byte[] b=Entry(a.File,checked((int)a.Size));Require(Sha(b)==a.Sha256,Bad);
            using var file=File.Open(stage.PathFor(a.File),FileMode.CreateNew,FileAccess.Write,FileShare.None);
            file.Write(b);
        }
        Require(SignedIndex.Inspect(stage.PathFor(m.Mod.File),m).Length==0,Bad);
        return new LocalR5(m);
    }
    public static async Task<string> Install(OpenWt ctx,string path,Func<string,string,string[],Task<int>> ask,Action commit,CancellationToken ct){
        ctx.Available();
        using var stage=new PrivateStage();
        var grant=await Task.Run(()=>Read(path,stage),ct);
        await ctx.Fixes.RequireTrialBase(ctx);
        await ctx.Center.Diagnose(ctx);
        string Guard(){
            ctx.Available();
            Require(!ctx.Center.Locked(SignedIndex.Fire)&&ctx.Library.Flag("ok"),"请先刷新模组并检查版本锁定。");
            var rows=ctx.Library.Rows("mods").Where(x=>x.Str("id")==SignedIndex.Fire).ToArray();
            Require(!Current(ctx),"已安装 2.3.0 R5，请在下载中心管理。");
            if(!ExistingPair.Present(ctx)){
                Require(rows.Length==0&&!File.Exists(ctx.At("Mod/wop.fc.zip")),"已装其他版本，请先用原配套入口回退。");
                return "未安装";
            }
            Require(TrialAi.VerifyCurrent(ctx)==TrialAi.Version&&rows.Length==1&&!rows[0].Flag("missing")&&rows[0].Str("error")=="","仅支持从已核实的 2.1.3 升级。");
            return TrialAi.Version;
        }
        var prior=Guard();
        if(prior==TrialAi.Version)await ExistingPair.BeforeLaunch(ctx);
        var plan=await PairBridge.Run(ctx,"preflight",stage.Root,local:grant);
        ct.ThrowIfCancellationRequested();
        if(await ask("安装陆战 AI 测试版",$"{prior} → 2.3.0 R5 · 普通陆历\n将备份现有文件，保留已有开关。可在下载中心撤回。\n开启指挥后，在地图偏好指定货运港口、瑞典或莫兹多克。仅一号布局生效。\n安装目录　"+ctx.Root,["备份并安装"])!=0)return "已取消，未安装。";
        ct.ThrowIfCancellationRequested();
        Require(Guard()==prior,"安装状态已变化，请重新预览。");
        commit();
        var done=await PairBridge.Run(ctx,"install",stage.Root,plan.Str("token"),local:grant);
        Require(done.Str("result")=="applied"&&TrialAi.VerifyCurrent(ctx)==Version,"请刷新陆战 AI 状态。");
        await ExistingPair.BeforeLaunch(ctx);
        return "陆战 AI 2.3.0 R5 已安装。可在下载中心调整开关或撤回。";
    }
}
