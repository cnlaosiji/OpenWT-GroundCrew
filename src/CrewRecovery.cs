namespace Wop;

// The local pointer contains only signed release bytes. It never supplies a path,
// a trust key or a command. Each installation has its own content-addressed vault.
static class CrewRecovery
{
    static string Vault(string root, bool create = false)
    {
        CrewSwap.CheckPath(root);
        string dir = Inside(root, ".groundcrew-stable");
        if (create) Directory.CreateDirectory(dir);
        CrewSwap.CheckPath(dir);
        return dir;
    }

    static CrewRelease Stable(Envelope e)
    {
        Require(CrewUpdate.Bound && e.Channel == "stable", "缺少可信稳定版清单");
        return CrewRelease.Verify(CrewUpdate.Key, e.Raw, e.Signature, "stable", "0.0.0");
    }

    static Envelope Read(string dir, string name)
    {
        var bytes = CrewRelease.Bounded(Inside(dir, name), 128 * 1024);
        return JsonSerializer.Deserialize<Envelope>(bytes, Json) ?? throw new InvalidDataException("清单无效");
    }

    static FileStream Open(string path, CrewRelease item)
    {
        Plain(path);
        var f = File.OpenRead(path);
        try
        {
            item.VerifyContent(f);
            item.VerifyProduct(path);
            f.Position = 0;
            return f;
        }
        catch { f.Dispose(); throw; }
    }

    static FileStream Load(string root, out Envelope envelope, out CrewRelease item)
    {
        var dir = Vault(root);
        envelope = Read(dir, "original.json");
        item = Stable(envelope);
        return Open(Inside(dir, item.Sha256 + ".exe"), item);
    }

    internal static void RequireOriginal(string root, string target)
    {
        using var saved = Load(root, out _, out var item);
        Require(item.Version == CrewUpdate.Current, "稳定版备份版本已变化");
        using var current = Open(target, item);
    }

    internal static async Task Preserve(string root)
    {
        Require(!CrewUpdate.IsBeta, "测试版不能覆盖稳定版备份");
        string dir = Vault(root, true);
        string target = Inside(root, CrewSwap.Name());
        string hash = Hash(target);
        // Resolve only this exact signed tag. A withdrawn release must not be
        // resurrected from stale local metadata. Latest is allowed only if identical.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        Envelope e;
        string url = CrewRelease.Repo + "/releases/download/v" + CrewUpdate.Current + "/latest.json";
        try
        {
            e = new Envelope(await CrewUpdate.Fetch(url, CrewRelease.MaxJson, timeout.Token).ConfigureAwait(false),
                await CrewUpdate.Fetch(url + ".sig", 90, timeout.Token).ConfigureAwait(false), "stable");
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            e = await CrewUpdate.Check("stable", timeout.Token).ConfigureAwait(false);
        }
        var item = Stable(e);
        Require(item.Version == CrewUpdate.Current && item.Sha256 == hash,
            "当前稳定版与签名清单不匹配，请先更新稳定版");
        using var source = Open(target, item);
        string file = Inside(dir, hash + ".exe");
        if (!File.Exists(file))
        {
            string temp = Inside(dir, Guid.NewGuid().ToString("N") + ".tmp");
            CrewSwap.Copy(source, temp);
            using (Open(temp, item)) { }
            File.Move(temp, file);
        }
        using (Open(file, item)) { }
        Atomic(Inside(dir, "original.json"), e);
        RequireOriginal(root, target);
    }

    internal static string Version
    {
        get
        {
            if (!CrewUpdate.IsBeta || !CrewUpdate.Bound) return "";
            try
            {
                _ = CrewSwap.Name();
                using var file = Load(Path.GetDirectoryName(CrewUpdate.Executable)!, out _, out var item);
                return item.Version;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return ""; }
        }
    }

    internal static async Task Arm()
    {
        Require(CrewUpdate.IsBeta, "仅测试版可回到稳定版");
        _ = CrewSwap.Name();
        using var file = Load(Path.GetDirectoryName(CrewUpdate.Executable)!, out var envelope, out _);
        await CrewSwap.Arm(envelope, file).ConfigureAwait(false);
    }
}
