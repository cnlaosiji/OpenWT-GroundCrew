// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Input stays on stdin. No archive-relative executable, script or import path.
delegate Task<JsonObject> HqCall(string root, JsonObject request, Action<string, int> progress);
static class HqBackend
{
    static readonly System.Reflection.Assembly Assembly = typeof(HqBackend).Assembly;
    static readonly string[] Files = Assembly.GetManifestResourceNames().Where(n => n.StartsWith("hq/")).ToArray();
    public static bool Available => new[] { "hq/hq.py" }.All(Files.Contains);
    public static async Task<JsonObject> Run(string root, JsonObject request, Action<string, int> progress)
    {
        Require(Available, "此版本未集成高清资源工具。");
        string op = request.Str("op");
        Require(request.Str("root") == root && !request.ContainsKey("token") && !request.ContainsKey("password") && (op == "scan" || op == "preview" && request.Str("action") == "install" || op == "recover" && HqService.Recoverable(root)), HqService.ReadOnly);
        using var temp = new PrivateStage();
        var held = new List<FileStream>();
        try
        {
            foreach (string name in Files)
            {
                string leaf = name[3..];
                Require(leaf == Path.GetFileName(leaf), "资源工具文件名无效");
                using var data = Assembly.GetManifestResourceStream(name)!;
                var dest = new FileStream(temp.PathFor(leaf), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read);
                held.Add(dest); await data.CopyToAsync(dest); dest.Flush(true);
            }
            Require(OpenWt.Detect(root) && Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(root)!).DriveType != DriveType.Network, "请使用本地 OpenWT 目录。");
            for (DirectoryInfo? at = new(root); at != null; at = at.Parent) Plain(at.FullName);
            string py = Inside(root, "runtime/python/python.exe");
            using var interpreter = File.Open(py, FileMode.Open, FileAccess.Read, FileShare.Read);
            Require(interpreter.Length > 0, "OpenWT Python 不可用。");
            var start = new ProcessStartInfo(py)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            foreach (var arg in new[] { "-I", "-B", "-X", "utf8", temp.PathFor("hq.py") }) start.ArgumentList.Add(arg);
            using var proc = Process.Start(start) ?? throw new IOException("资源工具启动失败");
            var stderr = proc.StandardError.BaseStream.CopyToAsync(Stream.Null);
            try { await proc.StandardInput.WriteLineAsync(request.ToJsonString()); }
            finally { proc.StandardInput.Close(); }
            JsonObject? result = null;
            bool invalid = false;
            var timer = Stopwatch.StartNew();
            while (await proc.StandardOutput.ReadLineAsync() is string line)
            {
                if (line.Length == 0) continue;
                if (result != null || line.Length > 4 * 1024 * 1024) { invalid = true; continue; }
                try
                {
                    var msg = JsonNode.Parse(line)!.AsObject();
                    if (msg.Str("type") == "progress")
                    {
                        var done = msg["done"]!.GetValue<long>(); var total = msg["total"]!.GetValue<long>();
                        if (timer.ElapsedMilliseconds >= 100 || done == total)
                        {
                            timer.Restart();
                            progress(Short(msg.Str("message")), total <= 0 ? -1 : (int)Math.Clamp(100d * done / total, 0d, 100d));
                        }
                    }
                    else if (msg.Str("type") == "result") result = msg;
                    else invalid = true;
                }
                catch { invalid = true; }
            }
            await proc.WaitForExitAsync(); await stderr;
            if (invalid || result == null || proc.ExitCode != 0 && result.Flag("ok")) throw new IOException("未收到有效结果，请刷新资源状态。");
            return result;
        }
        finally { foreach (var f in held) f.Dispose(); }
    }
    public static string Short(string value) => value[..Math.Min(280, value.Length)].Trim();
}

sealed record HqPart(string Id, string Name, string Status, long? InstalledBytes, long? SizeBytes, string Reason);
sealed record HqPack(string Id, string Name, string Status, long? InstalledBytes, long? SizeBytes, string Reason,
    bool Managed, bool CanInstall, bool CanUninstall, HqPart[] Components);

sealed class HqService
{
    public const string ReadOnly = "首测仅支持高清包检查";
    public static readonly string[] Ids = ["01", "02", "03", "04"];
    static readonly (string Id, string Name)[] Components = [("hq_tex", "通用高清纹理"), ("pkg_cockpits", "座舱"), ("pkg_infantry_hq", "步兵")];
    static string State(JsonObject? obj) => obj.Str("status") switch
    {
        "installed" => "installed",
        "partial" => "partial",
        "conflict" => "conflict",
        "absent" => "absent",
        _ => "unknown"
    };
    public static long? Bytes(JsonObject? obj, string field) => obj?[field] is JsonValue value && value.TryGetValue<long>(out var n) && n >= 0 ? n : null;
    static string Reason(JsonObject? obj) => HqBackend.Short(obj.Str("reason"));
    static HqPack Row(string id, JsonObject? item)
    {
        var children = item.Rows("components").ToArray();
        var parts = id != "01" ? Array.Empty<HqPart>() : Components.Select(c =>
        {
            var match = children.SingleOrDefault(p => p.Str("id") == c.Id);
            return new HqPart(c.Id, c.Name, State(match), Bytes(match, "installedBytes"), Bytes(match, "sizeBytes"), Reason(match));
        }).ToArray();
        string name = item.Str("name").Trim();
        if (name.Length == 0) name = id switch { "01" => "标准高清包", "02" => "陆战超高清包", "03" => "空战超高清包", _ => "地图环境超高清包" };
        // Eligibility for writes is separate from the backend’s inventory result.
        return new(id, name, State(item), Bytes(item, "installedBytes"), Bytes(item, "sizeBytes"), Reason(item), item.Flag("managed"), false, false, parts);
    }
    static HqPack[] Empty() => Ids.Select(id => Row(id, null)).ToArray();
    HqPack[] packs = Empty();
    string? archive;
    string hint = "";
    bool scanned, pending;
    long? freeBytes;
    public bool Pending(OpenWt ctx) => pending || Directory.Exists(ctx.At("work/groundcrew-hq/txn")) || File.Exists(ctx.At("work/groundcrew-hq/txn"));
    public static bool Recoverable(string root)
    {
        try
        {
            var path = Inside(root, "work/groundcrew-hq/txn/plan");
            if (!File.Exists(path)) return false;
            var plan = JsonNode.Parse(TextFile(path, 4000000));
            return plan.Str("action") is "install" or "uninstall" && CI.Equals(plan.Str("root"), root) && plan.Str("index") == "b7acfd8edf0cd979fff46988719b23872af4dcd81b21dc20124add7d47c8b25b" && Sha(plan.Str("checksum")) && plan?["keys"] is JsonArray { Count: > 0 };
        }
        catch { return false; }
    }
    public HqCall? Backend { get; } = HqBackend.Available ? HqBackend.Run : null;
    public object View(OpenWt ctx) => new
    {
        packs,
        scanned,
        freeBytes,
        pending = Pending(ctx),
        available = Backend != null,
        selected = Path.GetFileName(archive),
        hint = Backend == null ? "资源工具未接入" : hint,
        canRecover = Pending(ctx) && Recoverable(ctx.Root),
        readOnly = true
    };
    static string Size(long? b) => b switch
    {
        null => "未知",
        0 => "0 B",
        >= 1073741824 => $"{b / 1073741824d:0.##} GiB",
        >= 1048576 => $"{b / 1048576d:0.##} MiB",
        >= 1024 => $"{b / 1024d:0.##} KiB",
        _ => b + " B"
    };
    void Ready(OpenWt ctx, bool inspect)
    {
        ctx.Available(inspect);
        Require(Backend != null, "此版本未接入高清资源工具。");
        Require(!Standalone.Pending(ctx) && !PairBridge.Recovery(ctx) && !Directory.Exists(ctx.At("work/update-txn")) &&
            !Directory.Exists(ctx.At("work/mod-runtime/pending-change")) && !Directory.Exists(ctx.At("work/mod-mount-live")) &&
            !Directory.Exists(ctx.At("work/standalone-patch-txn")) && !File.Exists(ctx.At("work/decals-1.8.lock")), "请先完成其他事务并退出资源工具");
    }
    public void Select(string? file)
    {
        if (file != null)
        {
            Require(Path.IsPathFullyQualified(file) && !file.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(file)!).DriveType != DriveType.Network && Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(file), "请选择本地 ZIP。");
            Plain(file);
        }
        archive = file; freeBytes = null; scanned = false; packs = Empty(); hint = "";
    }
    async Task<JsonObject> Call(OpenWt ctx, JsonObject args, Action<string, int> progress)
    {
        args["root"] = ctx.Root;
        var report = await Backend!(ctx.Root, args, progress);
        if (report.Flag("pending")) pending = true;
        if (!report.Flag("ok")) throw new IOException(HqBackend.Short(report.Str("message")) is { Length: > 0 } m ? m : "操作失败，请刷新后重试。");
        return report;
    }
    public async Task Scan(OpenWt ctx, Action<string, int> progress)
    {
        scanned = false; freeBytes = null; packs = Empty(); hint = "";
        var request = new JsonObject { ["op"] = "scan" };
        if (archive != null) request["archive"] = archive;
        try
        {
            Ready(ctx, true);
            var result = await Call(ctx, request, progress);
            freeBytes = Bytes(result, "freeBytes");
            pending = result.Flag("pending");
            var rows = result.Rows("packs").ToArray();
            Require(rows.Length > 0 || pending, "没有收到资源清单，请重试。");
            packs = Ids.Select(id => Row(id, rows.SingleOrDefault(x => x.Str("id") == id))).ToArray();
            scanned = true; hint = HqBackend.Short(result.Str("message"));
        }
        catch { hint = "检查失败，请刷新"; throw; }
    }
    public async Task<string> Preview(OpenWt ctx, Action<string, int> progress)
    {
        Ready(ctx, false);
        Require(scanned && archive != null && File.Exists(archive), "请先选择 ZIP");
        var req = new JsonObject { ["op"] = "preview", ["action"] = "install", ["ids"] = new JsonArray("01"), ["archive"] = archive };
        var plan = await Call(ctx, req, progress);
        return Path.GetFileName(archive) + "\nZIP 大小与目录结构匹配，未校验包内文件内容。\n空间估算　" + Size(Bytes(plan, "requiredBytes")) + "\n可用空间　" + Size(Bytes(plan, "freeBytes"));
    }
    public async Task Recover(OpenWt ctx, Action<string, int> progress)
    {
        Ready(ctx, true);
        Require(Pending(ctx) && Recoverable(ctx.Root), "没有可恢复的高清资源事务");
        Select(null);
        try { await Call(ctx, new JsonObject { ["op"] = "recover" }, progress); }
        finally { await Scan(ctx, progress); }
        Require(!Pending(ctx), "资源事务尚未恢复");
    }
}
