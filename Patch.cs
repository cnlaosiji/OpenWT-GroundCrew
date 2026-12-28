namespace Wop;

record Change(string Path, string? Before, string After);
record Patch(string BaseVersion, string Engine, string Version, string? From, string? Notes, Change[] Files);
record Transaction(string Id, Patch Package, string? Previous);
record Journal(string Id, bool Undo);
sealed partial class Game
{
    string Pointer => At(Meta + "current.json");
    string JournalPath => At(Meta + "pending.json");
    string? Current() => File.Exists(Pointer) ? Parse<string?[]>(TextFile(Pointer)).Single() : null;
    string Slot(string id, string name)
    {
        Require(Guid.TryParseExact(id, "N", out _), "备份编号错误");
        return At(Meta + "backups/" + id + "/" + name);
    }
    Transaction History(string id)
    {
        var tx = Parse<Transaction>(TextFile(Slot(id, "receipt.json")));
        Require(tx.Id == id, "备份记录不一致"); Validate(tx.Package);
        return tx;
    }
    Patch? Receipt() => Current() is string id ? History(id).Package : null;
    static void Validate(Patch p)
    {
        Require(p.BaseVersion is "0.9.5+" or "0.9.5" && p.Engine == "2.61.0.11" && IsVersion(p.Version), "补丁版本不兼容");
        Require(p.Files is { Length: > 0 and <= 4000 }, "文件清单无效");
        var seen = new HashSet<string>(CI);
        foreach (var f in p.Files)
        {
            Relative(f.Path);
            bool managed = f.Path.StartsWith("backend/", StringComparison.Ordinal) && f.Path.EndsWith(".py", StringComparison.Ordinal)
             || f.Path.StartsWith("data/", StringComparison.Ordinal) && f.Path.EndsWith(".json", StringComparison.Ordinal)
             || f.Path is "client/game.vromfs.bin" or "client/aces.vromfs.bin" or "client/gui.vromfs.bin" or "client/win64/aces.exe";
            Require(managed && seen.Add(f.Path) && Sha(f.After) && (f.Before == null || Sha(f.Before)), "文件不受管理或校验值无效 " + f.Path);
        }
    }
    public Patch Review(string path)
    {
        Idle();
        using var z = ZipFile.OpenRead(path); ZipCheck(z, 4L << 30);
        var p = Parse<Patch>(ReadEntry(z.GetEntry("patch.json"))); Validate(p);
        var state = Inspect();
        Require(state.BaseVersion == p.BaseVersion && state.Engine == p.Engine, "此补丁不适用于当前底版 " + state.BaseVersion);
        var previous = Receipt();
        Require((p.From == null || p.From == previous?.Version) && (previous == null || Version.Parse(p.Version) > Version.Parse(previous.Version)), "本地补丁版本与升级路径不匹配");
        foreach (var f in p.Files)
        {
            var target = At(f.Path);
            Require(!Directory.Exists(target) && Digest(target) == f.Before, "发现本地改动，已停止覆盖 " + f.Path);
            Require(z.GetEntry("files/" + f.Path) != null, "补丁包缺少 " + f.Path);
        }
        return p;
    }
    static void WriteChecked(Stream input, string path, string digest)
    {
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(output); output.Flush(true);
        }
        Require(Hash(path) == digest, "内容校验未通过 " + Path.GetFileName(path));
    }
    void Put(string target, string source, string digest)
    {
        string tmp = At(Meta + "swap-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var input = File.OpenRead(source)) WriteChecked(input, tmp, digest);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(tmp, target, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public void Install(string package, string expected, Action<int>? progress = null)
    {
        using var held = File.Open(package, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(Hash(package) == expected, "补丁包已变化，请重新选择");
        var p = Review(package);
        var tx = new Transaction(Guid.NewGuid().ToString("N"), p, Current());
        using var zip = new ZipArchive(held, ZipArchiveMode.Read);
        long bytes = p.Files.Sum(f => zip.GetEntry("files/" + f.Path)!.Length + (f.Before == null ? 0 : new FileInfo(At(f.Path)).Length));
        var drive = new DriveInfo(Path.GetPathRoot(Root)!);
        Require(drive.AvailableFreeSpace > bytes + 64L * 1024 * 1024, "空间不足，无法暂存并备份");
        string receipt = Slot(tx.Id, "receipt.json");
        Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
        try
        {
            for (int i = 0; i < p.Files.Length; i++)
            {
                var f = p.Files[i];
                using (var source = zip.GetEntry("files/" + f.Path)!.Open())
                    WriteChecked(source, Slot(tx.Id, i + ".new"), f.After);
                if (f.Before != null)
                {
                    using var old = File.OpenRead(At(f.Path)); WriteChecked(old, Slot(tx.Id, i + ".old"), f.Before);
                }
                progress?.Invoke((i + 1) * 60 / p.Files.Length);
            }
            Atomic(receipt, tx); Idle();
            Atomic(JournalPath, new Journal(tx.Id, false));
            try
            {
                for (int i = 0; i < p.Files.Length; i++)
                {
                    var f = p.Files[i]; var target = At(f.Path);
                    Require(Digest(target) == f.Before, "文件已变化 " + f.Path);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(Slot(tx.Id, i + ".new"), target, true);
                    progress?.Invoke(60 + (i + 1) * 35 / p.Files.Length);
                }
                Require(p.Files.All(f => Hash(At(f.Path)) == f.After), "安装后复核失败");
                Atomic(Pointer, new[] { tx.Id }); File.Delete(JournalPath);
            }
            catch { Restore(tx); throw; }
        }
        finally
        {
            for (int i = 0; i < p.Files.Length; i++)
            {
                string tmp = Slot(tx.Id, i + ".new"); if (File.Exists(tmp)) File.Delete(tmp);
            }
        }
    }
    void Restore(Transaction tx)
    {
        var files = tx.Package.Files;
        for (int i = 0; i < files.Length; i++)
        {
            var f = files[i]; var actual = Digest(At(f.Path));
            Require(actual == f.Before || actual == f.After, "发现额外改动，已暂停恢复 " + f.Path);
            if (f.Before != null) Require(Digest(Slot(tx.Id, i + ".old")) == f.Before, "备份不完整 " + f.Path);
        }
        for (int i = files.Length - 1; i >= 0; i--)
        {
            var f = files[i]; var target = At(f.Path);
            if (Digest(target) == f.Before) continue;
            if (f.Before == null) File.Delete(target); else Put(target, Slot(tx.Id, i + ".old"), f.Before);
        }
        Require(files.All(f => Digest(At(f.Path)) == f.Before), "恢复后复核失败");
        Atomic(Pointer, new[] { tx.Previous }); File.Delete(JournalPath);
    }
    public void Rollback()
    {
        Idle(true);
        if (Pending)
        {
            var j = Parse<Journal>(TextFile(JournalPath)); Restore(History(j.Id)); return;
        }
        var tx = History(Current() ?? throw new InvalidOperationException("没有可用的回退副本"));
        Require(tx.Package.Files.All(f => Digest(At(f.Path)) == f.After), "安装后有额外改动，不能覆盖");
        for (int i = 0; i < tx.Package.Files.Length; i++)
            if (tx.Package.Files[i].Before is string hash) Require(Digest(Slot(tx.Id, i + ".old")) == hash, "备份校验失败");
        Atomic(JournalPath, new Journal(tx.Id, true)); Restore(tx);
    }
}
