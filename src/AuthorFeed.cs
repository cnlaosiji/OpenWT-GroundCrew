// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;

namespace Wop;

sealed record AuthorFile(string Role, string File, long Size, string Sha256, string Url);
sealed record AuthorMirror(string Provider, string Url);
sealed record AuthorMod(string Id, string Name, string Author, string Version, int ApiVersion, string BuildId,
    string Description, string[] Tags, AuthorFile[] Files, AuthorMirror[] Mirrors, string? AuthorUrl=null);
sealed record AuthorIndex(string Repository, string Tag, AuthorMod[] Mods);

// Author content is untrusted display metadata. Never pass it to the signed catalog installer.
static class AuthorFeed
{
    const int MaxIndex = 256 * 1024, MaxRelease = 4 * 1024 * 1024;
    const string Manifest = "groundcrew-mods.json", Prefix = "https://github.com/";
    const string Extended = "groundcrew-mods-v2.json";
    static readonly HttpClient Client = new(new HttpClientHandler { UseCookies=false, AllowAutoRedirect=false });
    public static string Normalize(string input)
    {
        var repo=Feed.Repository(input ?? "");
        Require(!repo[Prefix.Length..].Split('/')[0].EndsWith('-'), "仓库所有者名称无效");
        return repo;
    }
    static string Digest(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
    static void Shape(JsonElement node, string fields)
    {
        var remaining=fields.Split(' ').ToHashSet(StringComparer.Ordinal);
        Require(node.ValueKind==JsonValueKind.Object && node.EnumerateObject().All(p=>remaining.Remove(p.Name)) &&
            remaining.Count==0, "作者目录有缺少、重复或未知的字段");
    }
    static string Text(JsonElement value,int max,bool description=false)
    {
        string s=value.GetString() ?? "";
        Require(value.ValueKind==JsonValueKind.String && s.Length<=max && (description||!string.IsNullOrWhiteSpace(s)) &&
            !s.Any(c=>char.IsControl(c) && !(description && c is '\r' or '\n' or '\t')), "作者目录文本字段无效");
        return s;
    }
    static JsonElement[] Items(JsonElement node,int min,int max)
    {
        Require(node.ValueKind==JsonValueKind.Array && node.GetArrayLength()>=min && node.GetArrayLength()<=max,"作者目录列表数量异常");
        return node.EnumerateArray().ToArray();
    }
    static string ExternalUrl(string url)
    {
        Require(!Regex.IsMatch(Uri.UnescapeDataString(url),@"[\\\u061c\u200e\u200f\u202a-\u202e\u2066-\u2069]"),"外部链接含不安全字符");
        if(url.Any(char.IsWhiteSpace)||url.Contains('\\')||Uri.UnescapeDataString(url).Any(char.IsControl)||
            !Uri.TryCreate(url,UriKind.Absolute,out var u)||u.Scheme!="https"||!u.IsDefaultPort||u.IsLoopback||
            u.HostNameType!=UriHostNameType.Dns||u.UserInfo!=""||!url.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||
            url[8..].Split('/','?','#')[0].IndexOfAny(['@','%'])>=0 || url[8..].Split('/','?','#')[0].EndsWith(':'))
            throw new InvalidDataException("仅支持不含凭据的公开 HTTPS 链接");
        string host=u.IdnHost.TrimEnd('.');
        Require(host.Length<=253 && host.Contains('.') && !host.StartsWith("localhost.",StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".home.arpa",StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(host,@"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?!localhost$|local$|internal$|lan$|home$|localdomain$|test$|example$|invalid$|onion$)(?:[a-z]{2,63}|xn--[a-z0-9-]+)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),
            "外部链接域名无效");
        return u.AbsoluteUri;
    }
    static AuthorMirror Mirror(JsonElement m)
    {
        Shape(m,"provider url");
        return new(Text(m.GetProperty("provider"),40).Trim(),ExternalUrl(Text(m.GetProperty("url"),2048)));
    }
    sealed record Asset(long Size, string Hash, string Url);
    static (string tag, Dictionary<string,Asset> assets) Release(string repo,byte[] data)
    {
        Require(data.Length is >0 and <=MaxRelease,"Release 元数据过大或为空");
        using var doc=JsonDocument.Parse(data,new JsonDocumentOptions {MaxDepth=24,AllowDuplicateProperties=false});
        var root=doc.RootElement;
        Require(!root.GetProperty("draft").GetBoolean()&&!root.GetProperty("prerelease").GetBoolean(),"需要最新正式 Release");
        string tag=Text(root.GetProperty("tag_name"),128);
        Require(Regex.IsMatch(tag,@"\A[A-Za-z0-9][A-Za-z0-9._-]*\z"),"Release 标签无效");
        var assets=new Dictionary<string,Asset>(CI);
        foreach(var file in Items(root.GetProperty("assets"),1,512))
        {
            string name=Text(file.GetProperty("name"),255);
            if(name!=Manifest&&name!=Extended&&!name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))continue;
            string url=Text(file.GetProperty("browser_download_url"),1024);
            string expected=repo+"/releases/download/"+tag+"/"+name;
            Require(CI.Equals(expected,url)&&url.EndsWith("/"+tag+"/"+name,StringComparison.Ordinal),"Release 附件来源不一致");
            string digest=Text(file.GetProperty("digest"),71);
            Require(Regex.IsMatch(digest,@"\Asha256:[a-f0-9]{64}\z")&&assets.TryAdd(name,new(file.GetProperty("size").GetInt64(),digest[7..],url)),
                "Release 附件缺少 SHA-256 或文件名冲突");
        }
        Require(assets.ContainsKey(Manifest)&&assets[Manifest].Size is >0 and <=MaxIndex,"此仓库未提供有效的 "+Manifest);
        Require(!assets.TryGetValue(Extended,out var v2)||v2.Size is >0 and <=MaxIndex,"作者扩展目录大小无效");
        return(tag,assets);
    }
    public static AuthorIndex Parse(string input,byte[] raw,byte[] releaseJson)
    {
        var repo=Normalize(input);
        var (tag,assets)=Release(repo,releaseJson);
        bool extended=assets.ContainsKey(Extended);
        var header=assets[extended?Extended:Manifest];
        Require(raw.Length==header.Size && header.Hash==Digest(raw),"作者目录摘要不符，请刷新后重试");
        return ParseBody(repo,tag,extended,raw,assets);
    }
    static AuthorIndex ParseBody(string repo,string tag,bool extended,byte[] raw,Dictionary<string,Asset>? assets)
    {
        using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=10});
        var root=doc.RootElement;
        Shape(root,"schema product repository mods");
        Require(root.GetProperty("schema").GetInt32()==(extended?2:1) && root.GetProperty("product").GetString()=="OpenWT-GroundCrew-Mods"
            && CI.Equals(root.GetProperty("repository").GetString(),repo[Prefix.Length..]),"目录格式或来源不匹配");
        var ids=new HashSet<string>(CI);
        var names=new HashSet<string>(CI);
        AuthorMod Mod(JsonElement m)
        {
            const string fields="id name author version apiVersion buildId description tags files mirrors";
            string? homepage=null;
            if(extended && m.TryGetProperty("authorUrl",out var link))
            {
                Shape(m,fields+" authorUrl");
                homepage=ExternalUrl(Text(link,2048));
            }
            else Shape(m,fields);
            string Field(string name,int max)=>Text(m.GetProperty(name),max,name=="description");
            string id=Field("id",128),version=Field("version",MaxIndex);
            Require(id.Length>=2 && ids.Add(id) &&
                Regex.IsMatch(id,@"\A(?!core(?:\.|$)|(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|$))[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*\z")
                && m.GetProperty("apiVersion").GetInt32()==2 && Regex.IsMatch(version,@"\A[0-9]+\.[0-9]+\.[0-9]+\z"),
                "Mod ID 重复或不符合规范，或版本不受支持");
            var tags=Items(m.GetProperty("tags"),0,12).Select(t=>Text(t,24).Trim()).ToArray();
            Require(tags.Distinct(CI).Count()==tags.Length,"标签重复");
            var mirrors=Items(m.GetProperty("mirrors"),0,6).Select(Mirror).ToArray();
            int n=id==SignedIndex.Fire?2:1;
            var files=Items(m.GetProperty("files"),n,n).Select(f=>{
                Shape(f,"role file size sha256");
                string role=Text(f.GetProperty("role"),12), name=Text(f.GetProperty("file"),160);
                Require((role=="mod"&&name==id+".zip"||role=="adapter"&&id==SignedIndex.Fire&&name==id+".adapter.zip")
                    &&names.Add(name),"作者附件缺失或命名不符");
                if(assets==null)
                {
                    // Public Release path. Construct each URL here, never from an author's link.
                    long size=f.GetProperty("size").GetInt64();
                    var sha=Text(f.GetProperty("sha256"),64);
                    Require(size is >0 and <=134217728 && Regex.IsMatch(sha,@"\A[a-f0-9]{64}\z"),"附件长度或摘要不符合规范");
                    return new AuthorFile(role,name,size,sha,repo+"/releases/download/"+tag+"/"+name);
                }
                Require(assets.ContainsKey(name),"作者附件缺失或命名不符");
                var asset=assets[name];
                Require(asset.Size is >0 and <=134217728 && asset.Size==f.GetProperty("size").GetInt64()
                    && asset.Hash==Text(f.GetProperty("sha256"),64)&&asset.Url.EndsWith("/"+name,StringComparison.Ordinal),"附件大小或摘要不符");
                return new AuthorFile(role,name,asset.Size,asset.Hash,asset.Url);
            }).OrderBy(f=>f.Role=="mod"?0:1).ToArray();
            return new(id,Field("name",96),Field("author",96),version,2,Field("buildId",128),Field("description",2000),tags,files,mirrors,homepage);
        }
        return new(repo,tag,Items(root.GetProperty("mods"),1,128).Select(Mod).ToArray());
    }
    sealed class MissingPublic : Exception { }
    sealed class NoExtendedIndex : Exception { }
    static async Task<byte[]> Read(string url,int max,HttpClient? transport,CancellationToken ct,bool optional=false)
    {
        var uri=new Uri(url);
        for(int i=0;i<5;i++)
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/"+CrewUpdate.Current);
            using var response=await (transport??Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if(optional && i==0 && response.StatusCode==HttpStatusCode.NotFound) throw new NoExtendedIndex();
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location!=null)
            {
                uri=new Uri(uri,response.Headers.Location);
                Require(CrewUpdate.AllowedRedirect(uri),"拒绝非 GitHub 附件跳转");continue;
            }
            Require(response.StatusCode==HttpStatusCode.OK,response.StatusCode switch {
                HttpStatusCode.NotFound=>"未找到公开仓库或正式发行版。私有仓库请用离线预览。",
                HttpStatusCode.Forbidden=>"GitHub 拒绝访问此附件（403）", HttpStatusCode.TooManyRequests=>"附件请求过于频繁，请稍后重试",
                _=>"读取仓库失败，请检查网络"});
            Require((response.Content.Headers.ContentLength??0)<=max,"仓库响应过大");
            await response.Content.LoadIntoBufferAsync(max,ct);
            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        throw new InvalidDataException("仓库跳转过多");
    }
    // Only the public latest-download redirect can select the release tag.
    // Never retry a malformed, untrusted, or mismatched API response through this path.
    static async Task<AuthorIndex> PublicRelease(string repo,HttpClient? transport,CancellationToken ct)
    {
        foreach(string name in new[]{Extended,Manifest})
        {
            using var request=new HttpRequestMessage(HttpMethod.Get,repo+"/releases/latest/download/"+name);
            request.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/"+CrewUpdate.Current);
            using var reply=await (transport??Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            if(reply.StatusCode==HttpStatusCode.NotFound){if(name==Extended)continue;throw new MissingPublic();}
            if((int)reply.StatusCode is 408 or 429 or >=500)throw new MissingPublic();
            if(reply.StatusCode==HttpStatusCode.Forbidden)throw new InvalidDataException("GitHub 拒绝访问作者目录（403）。");
            string prefix=repo+"/releases/download/";
            var uri=reply.Headers.Location==null?null:new Uri(request.RequestUri!,reply.Headers.Location);
            if((int)reply.StatusCode is not (301 or 302 or 303 or 307 or 308)||uri==null||
               !uri.AbsoluteUri.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("未找到此公开仓库的最新作者目录");
            string[] parts=uri.AbsoluteUri[prefix.Length..].Split('/');
            Require(parts.Length==2&&parts[1]==name&&Regex.IsMatch(parts[0],@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z"),"作者目录发行标签无效");
            try{
                var bytes=await Read(uri.AbsoluteUri,MaxIndex,transport,ct,name==Extended);
                return ParseBody(repo,parts[0],name==Extended,bytes,null);
            }catch(NoExtendedIndex){ }
        }
        throw new InvalidDataException("该仓库没有可读取的作者目录");
    }
    public static Task<AuthorIndex> Load(string input,CancellationToken ct,HttpClient? transport=null)
    {
        string repo=Normalize(input);
        return GithubRequests.Share(repo.ToLowerInvariant(),transport,ct,
            token=>LoadOne(repo,transport,token));
    }
    static async Task<AuthorIndex> LoadOne(string repo,HttpClient? transport,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try{return await PublicRelease(repo,transport,timeout.Token).ConfigureAwait(false);}
        catch(Exception ex)when(ex is MissingPublic or HttpRequestException){
            timeout.Token.ThrowIfCancellationRequested();
        }
        var metadata=await GithubRequests.Metadata(repo,Client,transport,timeout.Token,bytes=>{_=Release(repo,bytes);return bytes;}).ConfigureAwait(false);
        var assets=Release(repo,metadata).assets;
        var manifest=assets[assets.ContainsKey(Extended)?Extended:Manifest];
        var raw=await Read(manifest.Url,MaxIndex,transport,timeout.Token).ConfigureAwait(false);
        return Parse(repo,raw,metadata);
    }
    // Only the verified Release entries determine the download paths. No author script runs.
    public static Task<string> Download(AuthorIndex index, string modId, string destinationFolder,
        Action<string,int> progress, CancellationToken ct, HttpClient? transport=null) => Task.Run(async ()=>{
        ct.ThrowIfCancellationRequested();
        var mod=index.Mods.SingleOrDefault(m=>m.Id==modId)??throw new InvalidDataException("该 Mod 已不在当前目录中，请刷新");
        string repo=Normalize(index.Repository);
        Require(Regex.IsMatch(index.Tag,@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\z")&&
            mod.Files.Length==(mod.Id==SignedIndex.Fire?2:1)&&mod.Files[0].Role=="mod","下载清单无效");
        string parent=Path.GetFullPath(destinationFolder);
        Require(Directory.Exists(parent),"请选择可写文件夹");
        var destination=Inside(parent,mod.Id+"-v"+mod.Version);
        Require(!Directory.Exists(destination)&&!File.Exists(destination),"此版本已存在，请选择其他目录。不会覆盖原有文件。");
        var temp=Inside(parent,".groundcrew-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var partials=new List<string>();
        bool complete=false;
        try
        {
            long total=mod.Files.Sum(f=>f.Size), done=0;
            for(int i=0;i<mod.Files.Length;i++)
            {
                ct.ThrowIfCancellationRequested();
                var f=mod.Files[i];
                Require(f.File==mod.Id+(i==0?".zip":".adapter.zip")&&f.Role==(i==0?"mod":"adapter")&&
                    f.Size is >0 and <=134217728 && CI.Equals(f.Url,repo+"/releases/download/"+index.Tag+"/"+f.File),
                    "附件来源与仓库不一致");
                string path=Inside(temp,f.File);
                partials.Add(path);
                var release=new Release(repo,index.Tag,f.File,mod.Version,f.Sha256,f.Size,"");
                await Feed.Download(release,path,p=>progress("下载 "+mod.Name,(int)((done*100+f.Size*p)*98/(total*100))),ct,transport??Client);
                done+=f.Size;
                using var zip=ZipFile.OpenRead(path);
                ZipCheck(zip,536870912);
                using var doc=JsonDocument.Parse(ReadEntry(zip.GetEntry(i==0?"mod.json":"adapter.json")));
                var root=doc.RootElement;
                var keys=new HashSet<string>(StringComparer.Ordinal);
                Require(root.EnumerateObject().All(p=>keys.Add(p.Name))&&root.GetProperty("id").GetString()==mod.Id&&
                    root.GetProperty("version").GetString()==mod.Version,"包内 Mod ID 或版本不符");
                if(i==0) Require(root.GetProperty("apiVersion").GetInt32()==mod.ApiVersion,"模组 API 版本不符");
                else Require(root.GetProperty("kind").GetString()=="groundcrew.session-adapter"&&
                    root.GetProperty("buildId").GetString()==mod.BuildId&&root.GetProperty("modSha256").GetString()==mod.Files[0].Sha256,
                    "火控适配文件不对应当前主包或游戏构建");
            }
            ct.ThrowIfCancellationRequested();
            Directory.Move(temp,destination);
            complete=true;
            progress("下载完成",100);
            return destination;
        }
        finally
        {
            if(!complete)
            {
                try
                {
                    Plain(temp);
                    foreach(var path in partials){Plain(path);File.Delete(path);}
                    Directory.Delete(temp,false);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
    },ct);

    public static Task<AuthorIndex> LoadOffline(string folder,CancellationToken ct)=>Task.Run(()=>{
        var metadata=CrewRelease.Bounded(Inside(folder,"release.json"),MaxRelease);
        using var release=JsonDocument.Parse(metadata);
        bool extended=release.RootElement.GetProperty("assets").EnumerateArray().Any(a=>a.GetProperty("name").GetString()==Extended);
        var raw=CrewRelease.Bounded(Inside(folder,extended?Extended:Manifest),MaxIndex);
        using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=10});
        var index=Parse(Prefix+doc.RootElement.GetProperty("repository").GetString(),raw,metadata);
        foreach(var file in index.Mods.SelectMany(m=>m.Files)){
            ct.ThrowIfCancellationRequested();
            var path=Inside(folder,file.File);
            Require(new FileInfo(path).Length==file.Size && Hash(path)==file.Sha256,"本地文件不匹配 "+file.File);
        }
        return index;
    },ct);
}
