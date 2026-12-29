// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

sealed class Station
{
    public const string CumulativeId = "groundcrew.fixes.v1_0_2";
    public const string NoticeId = "groundcrew.hide_model_notice";
    public JsonObject? Slots, Profile;
    public JsonArray? Vehicles;
    public string? Error;
    public object View(OpenWt ctx) => new
    {
        supported = ctx.Manifest.Str("buildId") == Standalone.Target,
        skip = ctx.Quick.State("logo"),
        logoError=ctx.Quick.Error("logo"),noticeError=ctx.Quick.Error("notice"),
        slots = Slots?["slots"],
        profile = Profile,
        vehicles = Vehicles,
        error = Error,
        notice = ctx.Quick.State("notice"),
        cumulativeId = CumulativeId
    };
    public static async Task<JsonObject> Run(OpenWt ctx, JsonObject request)
    {
        Require(request.Str("op") is "slots" or "load" or "vehicles" && request.All(p => p.Key is "op" or "slot"), "首测存档只读");
        ctx.Available();
        Require(ctx.Manifest.Str("buildId") == Standalone.Target, "当前仅支持 OpenWT 1.0.2 指定构建");
        var start = new ProcessStartInfo(ctx.At("runtime/python/python.exe"))
        {
            WorkingDirectory = ctx.Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string a in new[] { "-I", "-B", "-X", "utf8", "-c", Resource("station.py") }) start.ArgumentList.Add(a);
        using var p = Process.Start(start) ?? throw new IOException("无法运行本地存档工具");
        var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync();
        await p.StandardInput.WriteAsync(JsonSerializer.Serialize(new { request, allow = Parse<JsonObject>(Resource("limited.json")) }, Json));
        p.StandardInput.Close(); await p.WaitForExitAsync();
        var raw = await output; var err = await error;
        Require(raw.Length > 0, "读取失败 " + err[..Math.Min(240, err.Length)]);
        var report = Parse<JsonObject>(raw); Require(p.ExitCode == 0 && report.Flag("ok"), report.Str("error"));
        return report;
    }
    public async Task Refresh(OpenWt ctx)
    {
        if (ctx.Manifest.Str("buildId") != Standalone.Target) return;
        try
        {
            Error = null;
            Slots = await Run(ctx, new() { ["op"] = "slots" });
            if (Profile != null && !Slots.Rows("slots").Any(x => x.Str("slot") == Profile.Str("slot") && x.Str("revision") == Profile.Str("revision"))) Profile = null;
        }
        catch (Exception ex) { Error = ex.Message; Slots = null; Profile = null; }
    }
    public async Task Load(OpenWt ctx, string slot)
    {
        Require(Slots.Rows("slots").Any(x => x.Str("slot") == slot && x.Str("error") == ""), "请选择有效的本地存档");
        Profile = await Run(ctx, new() { ["op"] = "load", ["slot"] = slot });
    }
}
sealed partial class Shell
{
    async Task<string?> StationAction(OpenWt ctx, Command c)
    {
        var st = ctx.Station;
        ctx.Available();
        var op = c.Action[3..];
        if (op == "refresh") { await st.Refresh(ctx); return null; }
        if (op == "load") { await st.Load(ctx, c.Id ?? ""); return null; }
        if (op == "vehicles")
        {
            Progress("读取载具目录");
            st.Vehicles = (await Station.Run(ctx, new() { ["op"] = op }))["units"]!.AsArray(); return null;
        }
        throw new InvalidDataException("首测只读，暂不支持修改存档或资源。");
    }
}
