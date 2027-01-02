// SPDX-License-Identifier: GPL-3.0-only
using System.Buffers.Binary;
namespace Wop;

// Only WebView file handles reach this classifier. No archive member supplies
// an executable or output path. Compound packages stage exactly three blobs.
sealed record DropPlan(string Page, string Source, byte[][]? Parts = null, FireInstall? Fire = null)
{
    internal string[] WtxData {get;init;}=[];
    internal string[] WrappedBatch {get;init;}=[];
    internal bool WrappedVehicle {get;init;}
    internal string[]? Resources {get;init;}
    const string Index = "fixes-catalog.json", Signature = Index + ".sig", Package = Station.CumulativeId + ".zip";
    static readonly string[] Trio = [Index, Signature, Package];
    static readonly string[] Author = ["groundcrew-mods.json", "groundcrew-mods-v2.json", "release.json"];
    const string Mixed = "补丁、AI、升级包和高清包需单独添加，请与普通模组分开。";
    const string Launcher = "这是启动器本体，请打开「地勤站更新 → 关于与更新」。";
    const string Missing = "补丁文件不全，请一起拖入清单、签名和补丁 ZIP。";

    static bool Has(string dir, string name)
    {
        var file = Inside(dir, name);
        try { Require((File.GetAttributes(file) & FileAttributes.Directory) == 0, "附件应为文件"); return true; }
        catch (FileNotFoundException) { return false; }
    }
    static byte[] Read(string name, long size, Stream input)
    {
        FixesTransport.Limit(name, size);
        var data = new byte[(int)size]; input.ReadExactly(data);
        Require(input.ReadByte() == -1, "附件实际长度异常");
        return data;
    }
    internal static byte[][] CopyFolder(string dir) => Local(dir).Parts!;
    static DropPlan Local(string dir, string? selected = null, bool single = false)
    {
        var index = Has(dir, Index); var sig = Has(dir, Signature);
        var path = selected ?? Inside(dir, Package);
        if (single && !index && !sig)
        {
            using var file = File.OpenRead(path);
            Require(FixesTransport.IsBaseline(file), "缺少补丁清单和签名，无法验证此 ZIP。");
            return new("patches", path);
        }
        Require(index && sig && File.Exists(path), Missing);
        var blobs = Trio.Select(n =>
        {
            using var f = File.OpenRead(n == Package ? path : Inside(dir, n));
            return Read(n, f.Length, f);
        }).ToArray();
        return new("patches", dir, blobs);
    }
    static DropPlan Wrapper(string file, ZipArchive archive)
    {
        Require(new FileInfo(file).Length <= 16 << 20 && archive.Entries.Count <= 64, "综合补丁整包过大");
        ZipCheck(archive, 32 << 20);
        var blobs = Trio.Select(n =>
        {
            var entries = archive.Entries.Where(e => CI.Equals(e.Name, n)).ToArray();
            Require(entries.Length == 1 && entries[0].FullName == n, Missing);
            var entry = entries[0];
            Require(!entry.IsEncrypted && entry.CompressedLength <= 2 << 20, "补丁附件加密或过大");
            FixesTransport.Limit(n, entry.Length);
            using var stream = entry.Open();
            return Read(n, entry.Length, stream);
        }).ToArray();
        return new("patches", file, blobs);
    }
    // Bound the central directory before ZipArchive materializes the entries.
    static void Bound(FileStream input)
    {
        long size = input.Length;
        Require(size >= 22, "ZIP 不完整");
        byte[] tail = new byte[(int)Math.Min(size, 65557)];
        input.Position = size - tail.Length; input.ReadExactly(tail);
        var i = tail.AsSpan().LastIndexOf("PK\u0005\u0006"u8);
        Require(i >= 0 && i + 22 <= tail.Length && i + 22 + BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 20)) == tail.Length, "ZIP 目录损坏或不完整");
        long end = size - tail.Length + i;
        ulong count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(i + 10));
        ulong length = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 12));
        ulong start = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(i + 16));
        if (count == 65535 || length == uint.MaxValue || start == uint.MaxValue)
        {
            Require(end >= 76, "ZIP64 目录缺失");
            byte[] locator = new byte[20]; input.Position = end - 20; input.ReadExactly(locator);
            Require(locator.AsSpan(0, 4).SequenceEqual("PK\u0006\u0007"u8), "不支持分卷 ZIP");
            var off = BinaryPrimitives.ReadInt64LittleEndian(locator.AsSpan(8));
            Require(off >= 0 && off <= end - 76, "ZIP64 索引异常");
            byte[] record = new byte[56]; input.Position = off; input.ReadExactly(record);
            Require(record.AsSpan(0, 4).SequenceEqual("PK\u0006\u0006"u8), "ZIP64 目录损坏");
            end = off; count = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32));
            length = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(40));
            start = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(48));
        }
        Require(count is > 0 and <= 200000 && length is > 0 and <= 33554432 && start <= (ulong)end && length == (ulong)end - start, "ZIP 目录过大或不完整");
        input.Position = 0;
    }
    static bool HasNestedMod(string root)
    {
        // Same four-level selection as the native importer. Never descend into links.
        int remaining = 8192;
        bool Walk(string dir, int depth)
        {
            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                Require(--remaining >= 0, "目录过大，请直接拖入模组子目录。");
                Plain(child);
                if (Has(child, "mod.json") || (depth < 4 && Walk(child, depth + 1))) return true;
            }
            return false;
        }
        return Walk(root, 1);
    }
    static readonly string[] FireFiles = ["wop.fc.zip", "wop.fc.adapter.zip"];
    static DropPlan FireFolder(string dir)
    {
        var paths = FireFiles.Where(name => Has(dir, name)).Select(name => Inside(dir, name)).ToArray();
        return new("fire", dir, Fire: FireInstall.FromFiles(paths));
    }
    public static bool FireCandidate(string path) => Directory.Exists(path)
        ? FireFiles.Any(name => Has(path, name))
        : FireFiles.Contains(Path.GetFileName(path), CI);

    static DropPlan Inspect(string file)
    {
        string leaf = Path.GetFileName(file), dir = Path.GetDirectoryName(file)!;
        bool directory = Directory.Exists(file);
        if (directory || CI.Equals(leaf, "mod.json"))
        {
            string root = directory ? file : dir;
            bool fixes = Trio.Any(n => Has(root, n)), catalog = Has(root, "catalog.json") || Has(root, "catalog.json.sig"),
                author = Author.Any(n => Has(root, n)), mod = Has(root, "mod.json");
            Require(!Has(root, "OpenWTLauncher.exe"), Launcher);
            Require(new[] { fixes, catalog, author, mod }.Count(x => x) <= 1, Mixed);
            if (fixes) return Local(root);
            if (catalog)
            {
                Require(Has(root, "catalog.json") && Has(root, "catalog.json.sig"), "模组目录缺少 catalog.json 或签名。");
                return new("center", root);
            }
            if (author)
            {
                Require(Has(root, "release.json") && (Has(root, Author[0]) || Has(root, Author[1])), "请补齐作者清单和 release.json。");
                return new("authors", root);
            }
            if (directory && FireCandidate(root))
            {
                var entries = Directory.EnumerateFileSystemEntries(root).Take(129).ToArray();
                Require(!mod && entries.Length <= 128 && !entries.Any(f =>
                    !FireFiles.Contains(Path.GetFileName(f), CI) &&
                    (Directory.Exists(f) || Path.GetExtension(f).ToLowerInvariant() is ".zip" or ".7z" or ".rar" or ".openwt" or ".wop")), Mixed);
                return FireFolder(root);
            }
            Require(mod || HasNestedMod(root), "未找到受支持的目录清单或 mod.json。");
            return new("queue", root);
        }
        if (CI.Equals(leaf, "OpenWTLauncher.exe")) throw new InvalidDataException(Launcher);
        if (CI.Equals(leaf, Index) || CI.Equals(leaf, Signature)) return Local(dir);
        if (CI.Equals(leaf, "catalog.json") || CI.Equals(leaf, "catalog.json.sig") || Author.Contains(leaf, CI)) return Inspect(dir);
        var ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext is ".openwt" or ".wop" or ".openwtidx" or ".wopidx") return new("update", file);
        if(ext==".blk")return new("live",file);
        if (ext is ".7z" or ".rar") return new("queue", file);
        Require(ext == ".zip", "无法识别文件，请拖入补丁、模组或升级包。");
        using var input = File.OpenRead(file);
        Bound(input);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        var names = new HashSet<string>(zip.Entries.Select(e => e.Name), CI);
        if(CI.Equals(leaf,LocalR5.Package) || names.Contains("catalog.json")&&names.Contains("wop.fc.adapter.zip")&&names.Contains("wop.fc.zip"))
            return new("r5",file);
        Require(!names.Contains("OpenWTLauncher.exe"), Launcher);
        bool wrapper = names.Contains(Index) || names.Contains(Signature) || names.Contains(Package);
        bool patch = CI.Equals(leaf, Package) || names.Contains("fixes.json") && names.Contains("delta.json");
        bool standalone = zip.GetEntry("patch-manifest.json") != null;
        bool hq = FirstTest.HqName(leaf) || zip.Entries.Any(e => FirstTest.ResourcePath(e.FullName));
        bool ordinary = names.Contains("mod.json");
        Require(new[] { wrapper, patch, standalone, hq, ordinary }.Count(x => x) <= 1, Mixed);
        if(zip.GetEntry(KnownZtz.Entry)!=null)
        {
            _=KnownZtz.Read(input);
            return new("ztz",file);
        }
        if (wrapper) return Wrapper(file, zip);
        if (patch) return Local(dir, file, true);
        if (standalone) return new("update", file);
        if (hq) return new("hq", file);
        if(!ordinary) return new("live",file);
        Require(!names.Contains("wtx.mod.json"),"压缩包混有 WTX 和 OpenWT 清单，请分开提供。");
        var manifests=zip.Entries.Where(e=>CI.Equals(e.Name,"mod.json")).Take(2).ToArray();
        if(manifests is [var single] && single.Length is >0 and <=1048576)
        {
            JsonObject? doc=null;
            try { doc=JsonNode.Parse(ReadEntry(single),null,new JsonDocumentOptions{AllowDuplicateProperties=false}) as JsonObject; }
            catch(JsonException) { throw new InvalidDataException("模组清单格式异常或包含重复字段。"); }
            CheckProtocols(doc);
            if(doc!=null && !doc.ContainsKey("apiVersion") && (doc.ContainsKey("schema") || doc.ContainsKey("link_api")))
            {
                Require(doc.Str("schema")=="2" && doc.Str("execution") is "" or "declarative",
                    "这是 WTX Link 模组。脚本、插件和自定义载具需要作者移植。请选择无依赖的纯资源 ZIP。");
                return new("live",file){WtxData=[file]};
            }
            if(doc?.ContainsKey("vehicles")==true && (single.FullName.Count(c=>c=='/')>4 || single.Name!="mod.json"))
                return new("queue",file){WrappedVehicle=true};
        }
        return new("queue", file);
    }

    internal static void CheckProtocols(JsonNode? manifest)
    {
        if(manifest is JsonObject doc && doc.ContainsKey("apiVersion"))
            Require(!new[]{"schema","link_api","entrypoints","custom_units","script_patches","structured_patches"}.Any(doc.ContainsKey),
                "同一清单混用 WTX 与 OpenWT 协议，请作者提供独立的 OpenWT 包。");
    }

    internal static DropPlan Resolve(string[] paths)
    {
        Require(paths.Length is > 0 and <= 128, "每次请拖入 1 到 128 项。");
        foreach (string p in paths)
        {
            Require(Path.IsPathFullyQualified(p) && p.Length > 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && !p[2..].Contains(':') &&
                CI.Equals(Path.GetFullPath(p), p) && new DriveInfo(p[..3]).DriveType != DriveType.Network, "仅支持本机文件。");
            for (string? f = p; f != null; f = Path.GetDirectoryName(f)) Plain(f);
            Require(File.Exists(p) || Directory.Exists(p), "文件已移动或无法读取。");
        }
        Require(paths.Distinct(CI).Count() == paths.Length, "请勿重复拖入同一个文件。");
        if (paths.Any(p => FireFiles.Contains(Path.GetFileName(p), CI)))
        {
            Require(paths.Length <= 2 && paths.All(p => File.Exists(p) && FireFiles.Contains(Path.GetFileName(p), CI)) &&
                paths.Select(Path.GetFileName).Distinct(CI).Count() == paths.Length, Mixed);
            if (paths.Length == 1) return FireFolder(Path.GetDirectoryName(paths[0])!);
            return new("fire", paths[0], Fire: FireInstall.FromFiles(paths));
        }
        if (paths.Length == 3 && paths.Select(Path.GetFileName).ToHashSet(CI).SetEquals(Trio))
        {
            var dir = Path.GetDirectoryName(paths[0])!;
            Require(paths.All(p => CI.Equals(dir, Path.GetDirectoryName(p))), "补丁三件套必须放在同一目录。");
            return Local(dir);
        }
        if (paths.Length == 2 && paths.All(p => Trio.Contains(Path.GetFileName(p), CI))) throw new InvalidDataException(Missing);
        DropPlan Classify(string path)
        {
            try{return Inspect(path);}
            catch(Exception e) when(paths.Length>1 && e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException(Path.GetFileName(path)+"："+(e is InvalidDataException?e.Message:"无法读取，请检查文件或占用。"),e);
            }
        }
        var first = Classify(paths[0]);
        if(paths.Length==1)return first;
        var wrapped=new List<string>();var resources=new List<string>();var wtx=new List<string>();
        foreach(var path in paths)
        {
            var entry=path==paths[0]?first:Classify(path);
            if(entry.Page=="ztz"){wrapped.Add(path);continue;}
            if(entry.WrappedVehicle)wrapped.Add(path);
            wtx.AddRange(entry.WtxData);
            var page=entry.Page;
            Require(page is "queue" or "live",Mixed);
            if(page=="live")resources.Add(path);
        }
        if(wrapped.Count>0)return new DropPlan("queue",paths[0]){WrappedBatch=wrapped.ToArray()};
        return resources.Count==0 ? first : new DropPlan("live",paths[0]){Resources=resources.ToArray(),WtxData=wtx.ToArray()};
    }
}
