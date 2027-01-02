// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Separate fixed service manifests for public and local packages. The downloaded archives supply data, never the service.
static class TrialAi
{
    public const string Version = "2.1.3";
    const string Trust = "5f467f1b481f63bb0ea12db35d2c3b906130e13bb3258d1f340b80bfe696afe1";
    public const string Python = "3adbbf2af609e206e3ca18cd55fc7c4b52f5c8bb8218dd99fd5a9e50d7a193cd";
    static readonly string[] Files = ["pair.py","quick.py","engine.py","display.py","layout.py","bridge.py",
        "pins.json","artifacts.json","roster.delta.json","trust.json"];
    public static bool Supports(Offer m) => m is {Id:SignedIndex.Fire,Version:Version,Kind:"paired",VersionPatch:false}
        && m.BuildId == Standalone.Target && m.Mod.File == "wop.fc.zip" && m.Adapter?.File == "wop.fc.adapter.zip"
        && m.Mod.Sha256 == "fd0fd18513b7b9f9c0fdafe3b3017b6c3e2263237e3ba4eaa164a76b826c4bf5"
        && m.Adapter.Sha256 == "76e7c4f63520310bb0198846a33050d00d1890e6ac00135f0b7a94a613d705b5";
    public static bool Prior(string version) => version is "2.1.1" or "2.1.2";
    public static bool Current(OpenWt ctx)
    {
        if (!Fixes.Supported(ctx)) return false;
        var path = ctx.At("work/groundcrew-wop.fc/installed.json");
        if (!File.Exists(path)) return false;
        var version=Parse<JsonObject>(TextFile(path,8192)).Str("version");
        if (version is Version or LocalR5.Version) return true;
        if (!Prior(version)) return false;
        var patch=ctx.At("work/"+Station.CumulativeId+"/installed.json");
        return File.Exists(patch) && Parse<JsonObject>(TextFile(patch,8192)).Str("catalog")=="b1137ea69c56b0a4a02864e6ad092233c9c29fa30e051b04c1de1cc90ee30f32";
    }
    public static void Stage(PrivateStage dir, List<FileStream> locks,bool local=false)
    {
        string Write(string name)
        {
            using var src=typeof(TrialAi).Assembly.GetManifestResourceStream((local?"ai230.":"ai213.")+name)
                ?? throw new InvalidDataException("缺少陆战 AI 验证组件。");
            var f=File.Open(dir.PathFor(name),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read);
            locks.Add(f);src.CopyTo(f);f.Flush(true);f.Position=0;
            return Convert.ToHexStringLower(SHA256.HashData(f));
        }
        Require(Write("trust.json")==(local?LocalR5.Trust:Trust),"陆战 AI 服务清单不匹配。");
        locks[^1].Position=0;
        var manifest=JsonNode.Parse(locks[^1],null,new JsonDocumentOptions{AllowDuplicateProperties=false})!.AsObject();
        var files=manifest["files"]!.AsObject();
        Require(manifest.Str("id")==SignedIndex.Fire && manifest.Str("version")==(local?LocalR5.Version:Version) &&
            manifest.Str("buildId")==Standalone.Target && files.Count==9,"陆战 AI 服务版本异常。");
        foreach (string name in Files.Where(n=>n!="trust.json"))
            Require(Write(name)==files.Str(name),"陆战 AI 服务校验失败。");
    }
    public static string VerifyCurrent(OpenWt ctx)
    {
        Require(Current(ctx),"请先在下载中心检查陆战 AI。");
        var version=ExistingPair.Validate(ctx).Str("version");
        Require(version is Version or LocalR5.Version or "2.1.1" or "2.1.2","请先在下载中心检查陆战 AI。");
        return version;
    }
    public static async Task<JsonObject> Settings(OpenWt ctx, string? assignment=null)
    {
        VerifyCurrent(ctx);
        using var py=File.OpenRead(ctx.At("runtime/python/python.exe"));
        using var tool=File.OpenRead(ctx.At(OpenWt.ModTool));
        Require(Convert.ToHexStringLower(SHA256.HashData(py))==Python &&
            Convert.ToHexStringLower(SHA256.HashData(tool))=="b47470be3ee67bcfca2c9ba265682f9bdcc9c0e4c42b2d59dad14810c22d6ec2","设置工具已变化。");
        var response=await ctx.Tool(OpenWt.ModTool,assignment==null?["settings","get",SignedIndex.Fire]:["settings","set",SignedIndex.Fire,assignment]);
        var values=response["values"]?.AsObject();
        Require(response.Str(assignment==null?"id":"modId")==SignedIndex.Fire &&
            values?["command"]?.GetValue<bool>()!=null && values["fireControl"]?.GetValue<bool>()!=null,"无法核对陆战 AI 设置。");
        return values!;
    }
    public static async Task<string> Toggle(OpenWt ctx,Command c)
    {
        Require(c.Value==null && c.Id is "command" or "fireControl","陆战 AI 开关无效。");
        var report=await PairBridge.Run(ctx,"prelaunch");
        Require((report.Str("version") is Version or LocalR5.Version) && report.Flag("paired") && report.Flag("canRollback"),"请检查陆战 AI 状态。");
        var before=await Settings(ctx);
        Require(before.Flag(c.Id!)!=c.On,"设置已变化，请刷新。");
        await Settings(ctx,c.Id+(c.On?"=true":"=false"));
        var other=c.Id=="command"?"fireControl":"command";
        var after=await Settings(ctx);
        Require(after.Flag(c.Id!)==c.On && after.Flag(other)==before.Flag(other),"设置回读不符，请刷新。");
        return "已保存，下次启动生效。";
    }
}
