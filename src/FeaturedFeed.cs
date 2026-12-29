// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;

namespace Wop;

sealed record FeaturedItem(AuthorIndex Index, string Reason);
sealed record FeaturedResult(int Revision, FeaturedItem[] Items, string[] Warnings);

// Curation is a list of source identities, never installation authority or a download URL.
static class FeaturedFeed
{
    public const string Repository="https://github.com/cnlaosiji/OpenWT-GroundCrew-Community";
    internal const string Address="https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew-Community/main/featured.json";
    const int Limit=131072;
    static readonly HttpClient Client=new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false});
    sealed record Pick(string Repo,string Id,string Reason);
    static bool Clean(string s)=>!s.Any(char.IsControl) && !Regex.IsMatch(s,@"[\u061c\u200e\u200f\u202a-\u202e\u2066-\u2069]");
    static void Fields(JsonElement node,params string[] names)
    {
        var remaining=names.ToHashSet(StringComparer.Ordinal);
        Require(node.ValueKind==JsonValueKind.Object && node.EnumerateObject().All(f=>remaining.Remove(f.Name)) && remaining.Count==0,
            "社区精选名单有缺失、重复或未知字段");
    }
    static (int revision, Pick[] items) Parse(byte[] raw)
    {
        Require(raw.Length is >0 and <=Limit,"社区精选名单为空或过大");
        using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=5});
        var root=doc.RootElement;
        Fields(root,"schema","product","revision","items");
        int revision=root.GetProperty("revision").GetInt32();
        Require(root.GetProperty("schema").GetInt32()==1 && root.GetProperty("product").GetString()=="OpenWT-GroundCrew-Community" &&
            revision>0,"无法识别社区精选名单");
        var items=root.GetProperty("items");
        Require(items.ValueKind==JsonValueKind.Array&&items.GetArrayLength()<=128,"社区精选条目数量异常");
        var seen=new HashSet<string>(CI);
        var picks=new List<Pick>();
        foreach(var item in items.EnumerateArray())
        {
            Fields(item,"repository","id","reason");
            var slug=item.GetProperty("repository").GetString()??"";
            string url="https://github.com/"+slug;
            Require(AuthorFeed.Normalize(url)==url && !CI.Equals(url,Repository),"精选来源必须是作者仓库");
            var id=item.GetProperty("id").GetString()??"";
            Require(id.Length is >=2 and <=128 && Regex.IsMatch(id,@"\A(?!core(?:\.|\z)|(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|\z))[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*\z"),"精选 Mod ID 无效");
            var reason=(item.GetProperty("reason").GetString()??"").Trim();
            Require(reason.Length is >0 and <=160&&Clean(reason),"推荐理由为空、过长或含控制字符");
            Require(seen.Add(url+"#"+id),"同一仓库的 Mod 被重复收录");
            picks.Add(new(url,id,reason));
        }
        Require(picks.Select(x=>x.Repo).Distinct(CI).Count()<=32,"精选来源数量超出限制");
        return(revision,picks.ToArray());
    }
    static async Task<byte[]> Read(CancellationToken ct, HttpClient? transport)
    {
        using var req=new HttpRequestMessage(HttpMethod.Get,Address);
        req.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/"+CrewUpdate.Current);
        req.Headers.CacheControl=new(){NoCache=true};
        using var res=await (transport??Client).SendAsync(req,HttpCompletionOption.ResponseHeadersRead,ct);
        Require(res.StatusCode==HttpStatusCode.OK,"社区精选名单暂时无法访问，请稍后刷新");
        Require((res.Content.Headers.ContentLength??0)<=Limit,"社区精选名单过大");
        await res.Content.LoadIntoBufferAsync(Limit,ct);
        return await res.Content.ReadAsByteArrayAsync(ct);
    }
    public static async Task<FeaturedResult> Load(CancellationToken ct,HttpClient? transport=null)
    {
        ct.ThrowIfCancellationRequested();
        using var time=CancellationTokenSource.CreateLinkedTokenSource(ct);
        time.CancelAfter(TimeSpan.FromSeconds(40));
        var (revision,picks)=Parse(await Read(time.Token,transport).ConfigureAwait(false));
        var found=new FeaturedItem?[picks.Length];
        var warnings=new string?[picks.Length];
        // One catalog read per author repository. Preserve the editor's order across concurrent fetches.
        var groups=picks.Select((p,i)=>(p,i)).GroupBy(x=>x.p.Repo,CI);
        await Parallel.ForEachAsync(groups,new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=ct},async (group,token)=>{
            string slug=group.Key["https://github.com/".Length..];
            try
            {
                time.Token.ThrowIfCancellationRequested();
                var index=await AuthorFeed.Load(group.Key,time.Token,transport).ConfigureAwait(false);
                Require(CI.Equals(group.Key,index.Repository),"作者仓库不匹配");
                foreach(var (pick,i) in group)
                {
                    var mod=index.Mods.SingleOrDefault(m=>m.Id==pick.Id);
                    if(mod==null)warnings[i]=slug+" · "+pick.Id+" 已不在作者最新目录中";
                    else found[i]=new(index with { Mods=[mod] },pick.Reason);
                }
            }
            catch(GithubRequests.Unavailable ex){ warnings[group.First().i]=slug+" "+ex.Message; }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested)
            {
                warnings[group.First().i]=slug+" 加载超时，请刷新重试";
            }
            catch(Exception ex) when(ex is HttpRequestException or IOException or InvalidDataException or JsonException or
                KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
            {
                warnings[group.First().i]=slug+" 暂时无法读取，请检查作者的公开发行版";
            }
        }).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new(revision,found.OfType<FeaturedItem>().ToArray(),warnings.OfType<string>().ToArray());
    }
}
