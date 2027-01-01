// SPDX-License-Identifier: GPL-3.0-only
using Microsoft.Win32;
using System.Net.Http;

namespace Wop;

// Persist only subscription URLs. An author index never enters the signed catalog or installation queue.
sealed class AuthorShelf(string? file)
{
    sealed record Saved(int Schema, string[] Repositories);
    string[]? subscriptions;
    AuthorIndex? index;
    Dictionary<string, Uri> links = new(StringComparer.Ordinal);
    Dictionary<string, Uri> profiles = new(StringComparer.Ordinal);
    Dictionary<string, (AuthorIndex Index, string ModId)> downloads = new(StringComparer.Ordinal);
    Dictionary<string, FireInstall> installs = new(StringComparer.Ordinal);
    int? revision;
    string[] warnings = [];
    long generation;
    string SubscriptionPath => file ?? throw new InvalidOperationException("精选目录不使用个人订阅");
    object[] cards = [];
    string stamp = "";
    public bool Offline { get; private set; }
    public string Selected { get; private set; } = "";
    string[] Repositories
    {
        get
        {
            if (subscriptions != null) return subscriptions;
            var path = SubscriptionPath;
            Plain(path);
            if (!File.Exists(path)) return subscriptions = [];
            var saved = Parse<Saved>(TextFile(path, 1024 * 1024));
            Require(saved.Schema == 1 && saved.Repositories != null, "订阅配置格式有误");
            return subscriptions = saved.Repositories!.Select(AuthorFeed.Normalize).Distinct(CI).ToArray();
        }
    }
    void Store(string[] list)
    {
        var path = SubscriptionPath;
        Plain(Path.GetDirectoryName(path)!); Plain(path);
        var saved = new Saved(1, list);
        Require(JsonSerializer.SerializeToUtf8Bytes(saved, Json).Length <= 1024 * 1024, "订阅列表过大");
        Atomic(path, saved); subscriptions = list;
    }
    public void Subscribe(string input)
    {
        var url = AuthorFeed.Normalize(input.Trim());
        if (!Repositories.Contains(url, CI)) Store([.. Repositories, url]);
        Select(url);
    }
    public void Select(string input)
    {
        var match = Repositories.FirstOrDefault(x => CI.Equals(x, input));
        Require(match != null, "订阅已变化，请重新选择");
        if (!CI.Equals(Selected, match)) Clear();
        Selected = match!;
    }
    public void Remove(string input)
    {
        Require(Selected != "" && CI.Equals(Selected, input), "请选择要移除的订阅");
        Store(Repositories.Where(x => !CI.Equals(x, input)).ToArray());
        Clear(); Selected = "";
    }
    void Clear()
    {
        generation++; revision = null; warnings = [];
        index = null; cards = []; links.Clear(); profiles.Clear(); downloads.Clear(); installs.Clear(); Offline = false; stamp = "";
    }
    public async Task Refresh(CancellationToken ct, HttpClient? transport = null)
    {
        Require(Selected != "" && Repositories.Contains(Selected, CI), "请选择订阅");
        string url = Selected;
        Clear();
        var loaded = await AuthorFeed.Load(url, ct, transport);
        ct.ThrowIfCancellationRequested();
        Require(CI.Equals(url, loaded.Repository) && CI.Equals(url, Selected), "仓库不匹配");
        Accept(loaded, false);
    }
    public async Task Preview(string path, CancellationToken ct)
    {
        var loaded = await AuthorFeed.LoadOffline(path, ct);
        ct.ThrowIfCancellationRequested();
        Accept(loaded, true);
        Selected = "";
    }
    public async Task LoadFeatured(CancellationToken ct, HttpClient? transport = null)
    {
        Require(file == null, "精选目录独立读取");
        Clear();
        var request = generation;
        var result = await FeaturedFeed.Load(ct, transport);
        ct.ThrowIfCancellationRequested();
        Require(request == generation, "请使用最新的精选目录");
        var items = result.Items.Select(item =>
        {
            Require(item.Index.Mods.Length == 1, "精选条目应仅含一个模组");
            return (item.Index, item.Index.Mods[0], item.Reason);
        }).ToArray();
        Bind(items, false);
        revision = result.Revision;
        warnings = result.Warnings;
    }
    void Accept(AuthorIndex loaded, bool offline)
    {
        Require(file != null, "请选择作者仓库");
        Bind(loaded.Mods.Select(m => (loaded, m, "")).ToArray(), offline);
        index = loaded;
    }
    void Bind((AuthorIndex Source, AuthorMod Mod, string Reason)[] entries, bool offline)
    {
        var targets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        var pages = new Dictionary<string, Uri>(StringComparer.Ordinal);
        var packages = new Dictionary<string, (AuthorIndex Index, string ModId)>(StringComparer.Ordinal);
        var direct = new Dictionary<string, FireInstall>(StringComparer.Ordinal);
        var attachments = entries.SelectMany(e => e.Mod.Files).Select(f => new Uri(f.Url).GetLeftPart(UriPartial.Path)).ToHashSet(CI);
        bool IsAttachment(string address) => attachments.Contains(new Uri(address, UriKind.Absolute).GetLeftPart(UriPartial.Path));
        string? PackageKey(AuthorIndex source, string id)
        {
            if (offline) return null;
            var handle = Guid.NewGuid().ToString("N");
            packages.Add(handle, (source, id));
            return handle;
        }
        object Link(string address, bool profile = false)
        {
            var url = new Uri(address, UriKind.Absolute);
            Require(url.Scheme == "https" && url.UserInfo == "" && !url.IsLoopback && url.IsDefaultPort && url.HostNameType == UriHostNameType.Dns
                && !address.Any(char.IsControl) && !address.Contains('\\') && !IsAttachment(address), "外部链接无效");
            if (url.Host != url.IdnHost) url = new UriBuilder(url) { Host = url.IdnHost }.Uri;
            var key = Guid.NewGuid().ToString("N");
            if (profile) pages.Add(key, url);
            else targets.Add(key, url);
            return new { key, host = url.IdnHost + (url.IsDefaultPort ? "" : ":" + url.Port) };
        }
        // Only opaque handles are exposed to the page. Renew them for every successful load.
        var rows = entries.Select(entry =>
        {
            var m = entry.Mod;
            string? installKey = null;
            if (!offline && FireInstall.Matches(entry.Source, m))
            {
                installKey = Guid.NewGuid().ToString("N");
                direct.Add(installKey, FireInstall.FromCard(entry.Source, m));
            }
            return (object)new
            {
                featuredSource = file == null ? new { repository = entry.Source.Repository, tag = entry.Source.Tag, reason = entry.Reason } : null,
                m.Id,
                m.Name,
                m.Author,
                profile = string.IsNullOrWhiteSpace(m.AuthorUrl) || IsAttachment(m.AuthorUrl) ? null : Link(m.AuthorUrl, profile: true),
                m.Version,
                m.ApiVersion,
                m.BuildId,
                m.Description,
                m.Tags,
                installKey,
                downloadKey = PackageKey(entry.Source, m.Id),
                bytes = m.Files.Sum(f => f.Size),
                mirrors = m.Mirrors.Where(mirror => !IsAttachment(mirror.Url)).Select(mirror => new { mirror.Provider, link = Link(mirror.Url) }).ToArray()
            };
        }).ToArray();
        installs = direct;
        Offline = offline; cards = rows; links = targets; profiles = pages; downloads = packages; stamp = DateTime.Now.ToString("MM-dd HH:mm");
    }
    public FireInstall ResolveInstall(Command c)
    {
        if (Offline || c.Action != (file == null ? "featured-install" : "author-install") || c.On || c.Value != null ||
            c.Id == null || !installs.TryGetValue(c.Id, out var request)) throw new InvalidDataException("安装入口已失效，请刷新后重试。");
        return request;
    }
    public (AuthorIndex Index, string ModId) ResolveDownload(Command command)
    {
        Require(command.Action == "author-download" && command.Value == null && !command.On, "下载请求无效");
        if (Offline || command.Id == null || !downloads.TryGetValue(command.Id, out var package))
            throw new InvalidDataException("下载已失效，请重新读取在线目录");
        return package;
    }
    // Profile, mirror and download handles cannot be interchanged. If a mirror
    // duplicates a profile page, tracking parameters cannot bypass confirmation.
    public async Task Visit(Command command, Func<string, string, string[], Task<int>> ask, Action<Uri> openBrowser, CancellationToken ct)
    {
        bool profile = command.Action == "author-profile";
        Require((profile || command.Action == "author-open") && command.Value == null && !command.On, "链接请求无效");
        var table = profile ? profiles : links;
        if (command.Id == null || !table.TryGetValue(command.Id, out var destination))
            throw new InvalidDataException("链接已失效，请重新读取目录");
        ct.ThrowIfCancellationRequested();
        if (profile || profiles.Values.Any(page => CI.Equals(page.IdnHost, destination.IdnHost) && CI.Equals(page.AbsolutePath.TrimEnd('/'), destination.AbsolutePath.TrimEnd('/'))))
        {
            string detail = "这是作者自己放的链接，与启动器无关，请仔细甄别。\n\n域名　" + destination.IdnHost + "\n完整地址　" + destination.AbsoluteUri;
            if (await ask("访问作者主页", detail, ["继续访问"]) != 0) return;
            ct.ThrowIfCancellationRequested();
            Require(ReferenceEquals(table, profile ? profiles : links) && table.ContainsKey(command.Id), "目录已变化，请重新选择链接");
        }
        openBrowser(destination);
    }
    public object View() => file == null ? new { repository = FeaturedFeed.Repository, revision, warnings, mods = cards, stamp } : new
    {
        repositories = Repositories,
        selected = Selected,
        offline = Offline,
        repository = index?.Repository,
        tag = index?.Tag,
        mods = cards,
        stamp
    };
}

sealed partial class Shell
{
    readonly AuthorShelf authors = new(Path.Combine(Home, "author-subscriptions.json"));
    readonly AuthorShelf community = new(null);
    async Task AuthorAction(Command c, CancellationToken ct)
    {
        bool featured = c.Action.StartsWith("featured-", StringComparison.Ordinal);
        var catalog = featured ? community : authors;
        string? error = null, notice = null;
        try
        {
            if (featured)
            {
                Require(c.Action is "featured-refresh" or "featured-open" or "featured-profile" or "featured-download", "未知精选操作");
                if (c.Action != "featured-refresh") c = c with { Action = "author-" + c.Action[9..] };
            }
            switch (c.Action)
            {
                case "featured-refresh":
                    Require(c.Id == null && c.Value == null && !c.On, "精选来源固定");
                    Progress("读取社区精选", -1, true);
                    await community.LoadFeatured(ct);
                    break;
                case "author-list": break;
                case "author-add":
                case "author-select":
                case "author-refresh":
                    if (c.Action == "author-add") authors.Subscribe(c.Value ?? "");
                    else if (c.Action == "author-select") authors.Select(c.Id ?? "");
                    Progress("读取作者仓库", -1, true);
                    await authors.Refresh(ct);
                    break;
                case "author-remove":
                    Require(authors.Selected != "" && authors.Selected == c.Id, "请选择订阅");
                    if (await Ask("移除订阅", authors.Selected + "\n已有模组不受影响。", ["移除订阅"]) == 0)
                    {
                        authors.Remove(c.Id!); notice = "已移除订阅";
                    }
                    break;
                case "author-local":
                    var picker = new OpenFolderDialog { Title = "选择包含作者清单、release.json 和 ZIP 的目录" };
                    if (picker.ShowDialog(this) != true) break;
                    Progress("读取作者离线目录", -1, true);
                    await authors.Preview(picker.FolderName, ct);
                    break;
                case "author-download":
                    var package = catalog.ResolveDownload(c);
                    var folder = new OpenFolderDialog { Title = "选择 Mod 保存位置", Multiselect = false };
                    if (folder.ShowDialog(this) != true) { Send(new { type = "author-state", linkDone = true }); return; }
                    ct.ThrowIfCancellationRequested();
                    Require(ReferenceEquals(package.Index, catalog.ResolveDownload(c).Index), "目录已变化，请重试");
                    Progress("正在下载 Mod", -1, true);
                    string saved = await AuthorFeed.Download(package.Index, package.ModId, folder.FolderName, (label, pct) => Progress(label, pct, true), ct);
                    saved=Reports.Clean(saved); Send(new { type = "author-state", saved,reportId=RegisterReport(saved) });
                    return;
                case "author-profile":
                case "author-open":
                    await catalog.Visit(c, Ask, destination =>
                    {
                        using var browser = Process.Start(new ProcessStartInfo(destination.AbsoluteUri) { UseShellExecute = true });
                    }, ct);
                    Send(new { type = "author-state", linkDone = true });
                    return;
                default: throw new InvalidDataException("未知仓库操作");
            }
        }
        catch (OperationCanceledException) { error = c.Action == "author-download" ? (ct.IsCancellationRequested ? "已取消下载" : "下载超时，请重试。") : ct.IsCancellationRequested ? "已取消读取" : "读取超时，请重试。"; }
        catch (HttpRequestException) { error = c.Action == "author-download" ? "下载失败，请检查网络和文件权限。" : featured ? "无法读取社区精选，请检查网络后刷新。" : "无法读取最新正式发行版，请检查网络和仓库权限。"; }
        catch (GithubRequests.Unavailable ex) { error=ex.Message; }
        catch (InvalidDataException ex) { error = ex.Message.Length <= 220 ? ex.Message : "作者目录格式有误。"; }
        catch (Exception ex) when (c.Action == "author-download" && ex is IOException or UnauthorizedAccessException) { error = "保存失败，请检查文件夹权限和剩余空间。"; }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or FormatException or InvalidOperationException) { error = "作者清单或发行信息格式有误。"; }
        catch (Exception) { error = c.Action is "author-open" or "author-profile" ? "无法打开系统浏览器。" : featured ? "精选操作失败，请重试。" : "无法读取或保存订阅，请检查目录与文件。"; }
        object? shelf = null;
        try { shelf = catalog.View(); } catch { error = "无法读取订阅配置，请检查 author-subscriptions.json。"; }
        Send(new { type = "author-state", featured, shelf,error=error==null?null:Reports.Clean(error), notice });
    }
}
