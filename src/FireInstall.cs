// SPDX-License-Identifier: GPL-3.0-only
using System.Net.Http;

namespace Wop;

// The author shelf is a discovery UI only. Neither the package URL nor any
// execution policy is supplied by an author, a command or a dropped archive.
sealed class FireInstall
{
    const string Repository = "https://github.com/cnlaosiji/OpenWT-MyMods";
    public bool Trial { get; }
    static Offer Verify(bool trial)
    {
        byte[] Bytes(string name)
        {
            using var stream = typeof(FireInstall).Assembly.GetManifestResourceStream((trial ? "trial." : "fire.") + name)
                ?? throw new InvalidDataException("缺少陆战 AI 签名清单。");
            using var data = new MemoryStream();
            stream.CopyTo(data);
            return data.ToArray();
        }
        Require(CatalogSource.Bound, "未绑定目录公钥。");
        var index = SignedIndex.Verify(CatalogSource.Key, Bytes("catalog.json"), Bytes("catalog.json.sig"));
        Require(index.Schema == 2 && index.Mods is [var offer] && !offer.VersionPatch && PairBridge.Supports(offer)
            && offer.Version == (trial ? TrialAi.Version : "1.3.1"), "陆战 AI 签名清单与启动器不匹配。");
        return index.Mods[0];
    }
    public static bool Matches(AuthorIndex source, AuthorMod m)
    {
        if (!CI.Equals(source.Repository, Repository) || m.Id != SignedIndex.Fire || m.Version is not ("1.3.1" or TrialAi.Version) ||
            m.ApiVersion != 2 || m.Author != "松山猫" || !CatalogSource.Bound) return false;
        var offer = Verify(m.Version==TrialAi.Version);
        return m.BuildId == offer.BuildId && m.Files.Length == 2 &&
            offer.Assets().Zip(m.Files).All(p => p.First.File == p.Second.File && p.First.Size == p.Second.Size &&
                p.First.Sha256 == p.Second.Sha256 && p.Second.Role == (p.First == offer.Mod ? "mod" : "adapter") &&
                CI.Equals(p.Second.Url, Repository + "/releases/download/" + source.Tag + "/" + p.First.File));
    }
    readonly Dictionary<string,byte[]> local = new(CI);
    public bool Direct { get; }
    FireInstall(bool direct, bool trial) { Direct = direct; Trial = trial; }
    public static FireInstall Builtin() => new(true,false);
    public void Guard(OpenWt ctx)
    {
        if (!ExistingPair.Present(ctx)) return;
        Require(Trial && TrialAi.Prior(ExistingPair.Validate(ctx).Str("version")), ExistingPair.Message);
    }
    public static FireInstall FromCard(AuthorIndex source, AuthorMod mod)
    {
        Require(Matches(source, mod), "此模组暂不支持直接安装。");
        return new(true,mod.Version==TrialAi.Version);
    }
    public static FireInstall FromFiles(string[] paths)
    {
        FireInstall? request=null;
        var expected=Verify(false).Assets().Concat(Verify(true).Assets()).ToArray();
        Require(paths.Length is 1 or 2, "请单独拖入陆战 AI 文件。");
        foreach (var path in paths)
        {
            var options=expected.Where(a => CI.Equals(a.File,Path.GetFileName(path))).ToArray();
            for (string? p = path; p != null; p = Path.GetDirectoryName(p)) Plain(p);
            var bytes = CrewRelease.Bounded(path, (int)options.Max(a=>a.Size));
            string digest=Convert.ToHexStringLower(SHA256.HashData(bytes));
            int match=Array.FindIndex(options,a=>a.Size==bytes.Length && a.Sha256==digest);
            Require(match>=0,"陆战 AI 文件未通过校验，请从「社区精选」重新获取。");
            request ??= new(false,match==1);
            Require(request.Trial==(match==1),"陆战 AI 文件版本不一致，请使用同一版本的文件。");
            request.local.Add(options[match].File,bytes);
        }
        return request!;
    }
    public Offer Recheck() => Verify(Trial);
    public async Task Copy(PrivateStage stage, Action<string,int> progress, CancellationToken ct, HttpClient? transport = null)
    {
        var offer = Verify(Trial);
        int done = 0;
        foreach (var asset in offer.Assets())
        {
            ct.ThrowIfCancellationRequested();
            string path = stage.PathFor(asset.File);
            if (local.TryGetValue(asset.File, out var bytes))
            {
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(bytes);
            }
            else if (!Trial)
            {
                using var input=typeof(FireInstall).Assembly.GetManifestResourceStream("fire."+asset.File) ?? throw new InvalidDataException("缺少内置 AI 文件。");
                using var output=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                await input.CopyToAsync(output,ct);
            }
            else
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(55));
                var release = new Release(Repository, "mods-0003", asset.File, offer.Version, asset.Sha256, asset.Size, "");
                try
                {
                    await Feed.Download(release, path, p => progress("下载陆战 AI", done + p / 2), limit.Token, transport);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
                {
                    throw new IOException("未能获取陆战 AI，请检查网络后重试，或拖入完整的下载文件夹。", ex);
                }
            }
            SignedIndex.VerifyFile(path, asset);
            done += 50;
            progress("核验陆战 AI", done);
        }
    }
}

sealed partial class Shell
{
    async Task<string> InstallFire(OpenWt ctx, FireInstall request, CancellationToken token)
    {
        ctx.Available();
        Require(!waitingStart && !ctx.Hq.Pending(ctx), "请先完成当前任务。");
        if(await FinishAiRemoval(ctx,token,false) is string handled)return handled;
        request.Guard(ctx);
        writing = false;
        try
        {
            string result = await ctx.Center.Install(ctx, [SignedIndex.Fire], Ask,
                (s,n) => Progress(s,n,!writing), () => writing = true, token, fire: request);
            updates.Clear(); hints.Clear();
            Progress("刷新模组状态");
            await ctx.Center.Diagnose(ctx);
            await Scan();
            return result;
        }
        finally { writing = false; }
    }
}
