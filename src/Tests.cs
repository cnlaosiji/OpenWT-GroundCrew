using System.Net.Http;
namespace Wop;

// This suite owns a fresh temporary tree; never write to an existing game.
static class Tests
{
    sealed class MockHub(string json, byte[] bytes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.OK){RequestMessage=request};
            switch (request.RequestUri!.AbsoluteUri)
            {
                case "https://api.github.com/repos/example/test_mod/releases/latest":
                    response.Content = new StringContent(json);
                    break;
                case "https://github.com/example/test_mod/releases/download/v1.1.0/test_mod.zip":
                    response.StatusCode = System.Net.HttpStatusCode.Redirect;
                    response.Headers.Location = new Uri("https://release-assets.githubusercontent.com/item");
                    break;
                case "https://release-assets.githubusercontent.com/item":
                    response.Content = new ByteArrayContent(bytes);
                    break;
                default: throw new InvalidOperationException("Unexpected request");
            }
            return Task.FromResult(response);
        }
    }
    static readonly List<string> Passed = [];
    static void Check(bool ok, string title)
    {
        Require(ok, "FAILED: " + title); Passed.Add(title);
    }
    static void Blocked(Action action, string title)
    {
        try { action(); } catch (InvalidDataException) { Passed.Add(title); return; }
        throw new Exception("Not blocked: " + title);
    }
    static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static string Zip(string root, Dictionary<string, string> contents)
    {
        var file = Path.Combine(root, Guid.NewGuid().ToString("N") + ".zip");
        using var z = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (key, value) in contents)
        {
            using var stream = z.CreateEntry(key).Open(); stream.Write(Encoding.UTF8.GetBytes(value));
        }
        return file;
    }
    public static int Run(string output)
    {
        var tmp = Directory.CreateTempSubdirectory("WopLauncher-");
        try
        {
            var root = tmp.FullName;
            void Write(string file, string text)
            {
                var target = Inside(root, file); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.WriteAllText(target, text);
            }
            Write("WarThunderOffline.exe", "stub"); Write("Start-Offline.ps1", "stub"); Write("client/win64/aces.exe", "stub");
            Write("data/client-build.json", "{\"clientVersion\":\"2.61.0.11\"}");
            Write("Save/user/keep", "progress"); Write("client/config.blk", "my settings");
            Write("backend/mod_loader.py", "old");
            Write("backend/sample.py", "local");
            var marks = new Fingerprints(new() { ["backend/mod_loader.py"] = [Sha256("old"), Sha256("plus")] },
                new() { ["backend/sample.py"] = Sha256("base") }, new() { ["backend/sample.py"] = Sha256("local") });
            bool occupied = false;
            var game = new Game(root, marks, () => occupied);
            string Pack(string from, string? prior, string ver, string src, string dest, bool extra = false)
            {
                var changes = new List<Change> { new("backend/sample.py", Sha256(src), Sha256(dest)) };
                var payload = new Dictionary<string, string> { { "files/backend/sample.py", dest } };
                if (extra)
                {
                    changes.Add(new("data/new.json", null, Sha256("{}"))); payload.Add("files/data/new.json", "{}");
                }
                var p = new Patch(from, "2.61.0.11", ver, prior, null, changes.ToArray());
                payload.Add("patch.json", JsonSerializer.Serialize(p, Json));
                return Zip(root, payload);
            }
            var old = Pack("0.9.5", null, "1.0.0", "local", "patched", true);
            var first = Pack("0.9.5+", null, "1.0.0", "local", "patched", true);
            var next = Pack("0.9.5+", "1.0.0", "1.1.0", "patched", "latest");
            Check(game.Inspect().BaseVersion == "0.9.5", "0.9.5 recognition");
            Write("backend/mod_loader.py", "supported variation");
            marks.Markers["backend/mod_loader.py"] = [Sha256("old"), Sha256("plus"), Sha256("supported variation")];
            Check(game.Inspect().BaseVersion == "0.9.5+", "manifest-backed local variation");
            Write("backend/mod_loader.py", "unknown variation");
            Check(game.Inspect().BaseVersion == "未知", "unknown variation stays blocked");
            Write("backend/mod_loader.py", "old");
            string[] Classify(object sample) => ModTags.Classify(JsonSerializer.SerializeToNode(sample));
            Check(Classify(new { vehicles = "vehicles.json" }).SequenceEqual(["载具"]), "legacy vehicle category");
            Check(Classify(new { patches = new[] { new { target = "core.map.demo" } } }).SequenceEqual(["修复补丁", "地图"]), "map fix categories");
            Check(Classify(new { provides = new[] { new { type = "mission.blueprint" }, new { type = "mode.custom" } } }).SequenceEqual(["任务", "玩法"]), "mission and mode categories");
            Check(Classify(new { mechanics = "rules.json" }).SequenceEqual(["规则"]), "rules category");
            Check(Classify(new { provides = new[] { new { type = "map.custom" } } }).SequenceEqual(["地图"]), "standalone map category");
            Check(Classify(new { tags = new[] { "skin", "audio" } }).SequenceEqual(["声音", "涂装"]), "mixed optional tags");
            Check(OpenWt.Diagnostic("Unverified mode GUI source scripts/respawn/respawn.nut").Contains("校验（respawn.nut）"), "OpenWT GUI mismatch diagnostic");
            var start = game.LaunchInfo();
            Check(start.UseShellExecute && start.WorkingDirectory == root &&
                start.FileName == game.At("WarThunderOffline.exe"), "Windows launch entry and working directory");
            occupied = true;
            Blocked(() => game.LaunchInfo(), "prevent a second launch while busy");
            Blocked(() => game.Review(first), "prevent patching while busy");
            occupied = false;
            Blocked(() => game.Review(first), "mismatched base");
            game.Install(old, Hash(old));
            Check(game.Inspect().Patch == "v1.0.0", "0.9.5 direct upgrade");
            game.Rollback();
            Check(!File.Exists(game.At("data/new.json")) && Hash(game.At("backend/sample.py")) == Sha256("local"), "rollback restores old and removes new");
            Write("backend/mod_loader.py", "plus");
            Check(game.Inspect().Patch == "本机增强版", "enhancement detection");
            Write("backend/sample.py", "custom");
            Blocked(() => game.Review(first), "local conflict");
            Write("backend/sample.py", "local");
            Blocked(() => game.Install(first, Hash(next)), "wrong ZIP digest");
            var protectedPath = new Patch("0.9.5+", "2.61.0.11", "1.0.0", null, null, [new("Save/user/keep", Sha256("progress"), Sha256("bad"))]);
            var unsafePatch = Zip(root, new() { { "patch.json", JsonSerializer.Serialize(protectedPath, Json) }, { "files/Save/user/keep", "bad" } });
            Blocked(() => game.Review(unsafePatch), "save write denied");
            var invalid = Zip(root, new() { { "patch.json", "{}" }, { "../oops", "bad" } });
            Blocked(() => game.Review(invalid), "traversal rejected");
            try { game.Install(first, Hash(first), p => { if (p > 60) throw new IOException("test interruption"); }); }
            catch (IOException ex) when (ex.Message == "test interruption") { }
            Check(!game.Pending && File.ReadAllText(game.At("backend/sample.py")) == "local", "interrupted write recovery");
            game.Install(first, Hash(first));
            Check(game.Inspect().Patch == "v1.0.0", "0.9.5+ direct upgrade");
            var tx = Parse<string[]>(TextFile(game.At(".wop-launcher/current.json")))[0];
            Atomic(game.At(".wop-launcher/pending.json"), new Journal(tx, false));
            Check(game.Inspect().Recovery, "pending transaction detected");
            Blocked(() => game.LaunchInfo(), "launch blocked during pending recovery");
            game.Rollback();
            Check(!game.Pending && game.Inspect().Patch == "本机增强版", "restart recovery");
            game.Install(first, Hash(first)); game.Install(next, Hash(next));
            Check(game.Inspect().Patch == "v1.1.0", "incremental upgrade");
            Write("data/new.json", "untracked edit");
            Check(game.Inspect().BaseVersion == "未知", "detect edits to earlier patch files");
            Write("data/new.json", "{}");
            Write("backend/sample.py", "custom"); Blocked(game.Rollback, "protect later edits"); Write("backend/sample.py", "latest");
            game.Rollback(); game.Rollback();
            Check(File.ReadAllText(game.At("Save/user/keep")) == "progress" && File.ReadAllText(game.At("client/config.blk")) == "my settings", "save and config unchanged");
            string repo = "https://github.com/example/test_mod";
            string Doc(string id, string v) => JsonSerializer.Serialize(new { apiVersion = 1, id, version = v, github = repo, author = "Test" });
            string Mod(string id, string v) => Zip(root, new() { { "mod.json", Doc(id, v) }, { "mechanics.json", "{}" } });
            Write("Mod/m1agds/mod.json", Doc("m1agds", "1.0.0"));
            Blocked(() => game.Toggle("m1agds", false), "built-in protected");
            Blocked(() => game.ReviewMod(Mod("zbd100", "1.1.0")), "built-in import rejected");
            var pkg = Mod("test_mod", "1.0.0"); game.InstallMod(pkg, Hash(pkg));
            game.Toggle("test_mod", false);
            Check(!game.Mods().Single(m => m.Id == "test_mod").Enabled, "disable persisted");
            var newer = Mod("test_mod", "1.1.0");
            Blocked(() => game.ReviewMod(newer, "test_mod", "1.1.1"), "release and manifest mismatch");
            game.InstallMod(newer, Hash(newer), "test_mod", "1.1.0");
            Check(!game.Mods().Single(m => m.Id == "test_mod").Enabled, "update preserves switch");
            Write("Mod/local/mod.json", Doc("local", "1.0.0"));
            var local = Mod("local", "1.1.0"); game.InstallMod(local, Hash(local));
            Check(game.Mods().Single(m => m.Id == "local").Version == "1.1.0", "folder to ZIP update");
            Blocked(() => Feed.Repository("https://github.com.evil/owner/repo"), "invalid update source");
            var meta = JsonSerializer.SerializeToElement(new { draft = false, prerelease = false, tag_name = "v1.1.0", assets = new[] { new { name = "test_mod.zip", size = new FileInfo(newer).Length, digest = "sha256:" + Hash(newer) } } });
            Check(Feed.Decode(repo, "test_mod.zip", meta).Digest == Hash(newer), "GitHub release fixture");
            Blocked(() => Feed.Decode(repo, "other.zip", meta), "missing asset");
            using var http = new HttpClient(new MockHub(meta.GetRawText(), File.ReadAllBytes(newer)));
            var release = Feed.Latest(repo, "test_mod.zip", default, http).GetAwaiter().GetResult();
            var download = Path.Combine(root, "download.zip");
            int pct = 0;
            Feed.Download(release, download, p => pct = p, default, http).GetAwaiter().GetResult();
            Check(pct == 100 && Hash(download) == Hash(newer), "mock GitHub latest, redirect, download and SHA-256");
            Blocked(() => Feed.Download(release with { Digest = Hash(pkg) }, download + ".bad", _ => { }, default, http).GetAwaiter().GetResult(), "download digest mismatch");
            Atomic(output, new { passed = Passed.Count, checks = Passed, catalogBound=CatalogSource.Bound, launcherBound=CrewUpdate.Bound }); return 0;
        }
        catch (Exception e) { Atomic(output, new { passed = Passed.Count, error = e.ToString() }); return 1; }
        finally
        {
            if (tmp.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && tmp.Name.StartsWith("WopLauncher-") && tmp.LinkTarget == null) tmp.Delete(true);
        }
    }
}
