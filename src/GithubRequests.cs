// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Globalization;
namespace Wop;

// No credentials, response bodies or repository names in the durable quota record.
internal static class GithubRequests
{
    internal sealed class Unavailable(string message) : IOException(message);
    static readonly object Sync = new();
    static readonly SemaphoreSlim ApiGate = new(1, 1);
    static long until;
    internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static string Cooldown => Inside(CrewUpdate.Home, "github-api-cooldown.json");
    static long Saved()
    {
        try
        {
            var doc = JsonNode.Parse(CrewRelease.Bounded(Cooldown, 512))!;
            return doc["untilUtc"]!.GetValue<long>();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return 0; }
    }
    static void Pause(long end)
    {
        string time = DateTimeOffset.FromUnixTimeSeconds(end).ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        throw new Unavailable("GitHub API 已限流，" + time + " 后可重试（本地时间）。");
    }
    static void Before()
    {
        lock (Sync)
        {
            long now = Now, disk = Saved();
            if (disk > now && disk - now <= 86400) until = Math.Max(until, disk);
            if (until > now && until - now <= 86400) Pause(until);
            until = 0;
        }
    }
    static void Observe(HttpResponseMessage res)
    {
        static long Header(HttpResponseMessage r, string name) => r.Headers.TryGetValues(name, out var values) &&
            long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
        long now = Now;
        bool empty = Header(res, "X-RateLimit-Remaining") == 0;
        var after = res.Headers.RetryAfter;
        bool denied = res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests;
        if (!empty && res.StatusCode != HttpStatusCode.TooManyRequests && !(denied && after != null))
        {
            if (res.StatusCode == HttpStatusCode.Forbidden) throw new Unavailable("GitHub API 拒绝访问（403），请检查仓库权限。");
            return;
        }
        long reset = empty ? Header(res, "X-RateLimit-Reset") : 0;
        long retry = after?.Date?.ToUnixTimeSeconds() ?? (after?.Delta is { } d ? now + (long)Math.Ceiling(d.TotalSeconds) : 0);
        long end = Math.Max(reset, retry);
        if (end <= now) end = now + 60;
        lock (Sync)
        {
            until = Math.Max(until, Math.Min(end, now + 86400));
            try { Atomic(Cooldown, new { untilUtc = until }); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
            if (denied) Pause(until);
        }
    }
    internal static async Task<HttpResponseMessage> Send(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        var u = request.RequestUri!;
        Require(u is { Scheme: "https", Host: "api.github.com", IsDefaultPort: true, UserInfo: "", Fragment: "" } && request.Method == HttpMethod.Get, "无效 GitHub API 请求");
        await ApiGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Before();
            var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            try
            {
                Require(reply.RequestMessage?.RequestUri == u, "GitHub API 来源异常");
                Observe(reply);
                return reply;
            }
            catch { reply.Dispose(); throw; }
        }
        finally { ApiGate.Release(); }
    }

    // One job per endpoint. A departing caller does not cancel other callers.
    sealed class Job<T>
    {
        public readonly CancellationTokenSource Stop = new();
        public required Task<T> Task;
        public int Count;
    }
    sealed class Pool<T>
    {
        internal readonly Dictionary<string, Job<T>> Jobs = new(StringComparer.Ordinal);
        internal static readonly Pool<T> Direct = new();
        internal static readonly ConditionalWeakTable<HttpClient, Pool<T>> Injected = new();
    }
    internal static async Task<T> Share<T>(string key, HttpClient? transport, CancellationToken ct, Func<CancellationToken, Task<T>> read)
    {
        ct.ThrowIfCancellationRequested();
        var pool = transport == null ? Pool<T>.Direct : Pool<T>.Injected.GetValue(transport, _ => new());
        Job<T> job;
        lock (pool)
        {
            if (!pool.Jobs.TryGetValue(key, out job!))
            {
                job = new Job<T> { Task = null! };
                var cancel = job.Stop.Token;
                job.Task = Task.Run(() => read(cancel));
                pool.Jobs.Add(key, job);
                _ = job.Task.ContinueWith(t =>
                {
                    _ = t.Exception;
                    lock (pool)
                    {
                        if (pool.Jobs.GetValueOrDefault(key) == job) pool.Jobs.Remove(key);
                    }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            job.Count++;
        }
        try
        {
            var result = await job.Task.WaitAsync(ct).ConfigureAwait(false);
            return result;
        }
        finally
        {
            bool last;
            lock (pool)
            {
                last = --job.Count == 0;
                if (last && pool.Jobs.GetValueOrDefault(key) == job) pool.Jobs.Remove(key);
            }
            if (last)
            {
                if (!job.Task.IsCompleted) await job.Stop.CancelAsync().ConfigureAwait(false);
                job.Stop.Dispose();
            }
        }
    }
    // Cache only after the consumer has validated the complete response.
    // Each subsequent asset still goes through that consumer's own checks.
    sealed class RepoCache
    {
        const int Capacity = 24 << 20;
        const long Life = 30 * 60 * 1000;
        readonly Dictionary<string, (byte[] Bytes, long Created, long Used)> items = new(StringComparer.Ordinal);
        int total;
        void Remove(string key)
        {
            if (items.Remove(key, out var old)) total -= old.Bytes.Length;
        }
        public byte[]? Get(string key)
        {
            lock (items)
            {
                if (!items.TryGetValue(key, out var item)) return null;
                var now = Environment.TickCount64;
                if (now - item.Created is < 0 or >= Life) { Remove(key); return null; }
                items[key] = (item.Bytes, item.Created, now);
                return item.Bytes;
            }
        }
        public void Save(string key, byte[] bytes)
        {
            lock (items)
            {
                if (items.TryGetValue(key, out var old) && ReferenceEquals(old.Bytes, bytes)) return;
                Remove(key);
                long now = Environment.TickCount64;
                while (items.Count >= 256 || total + bytes.Length > Capacity) Remove(items.MinBy(p => p.Value.Used).Key);
                items[key] = (bytes, now, now);
                total += bytes.Length;
            }
        }
    }
    static readonly RepoCache DirectRepos = new();
    static readonly ConditionalWeakTable<HttpClient, RepoCache> InjectedRepos = new();
    internal static async Task<T> Metadata<T>(string repo, HttpClient client, HttpClient? transport, CancellationToken ct, Func<byte[], T> decode)
    {
        ct.ThrowIfCancellationRequested();
        string url = "https://api.github.com/repos/" + repo["https://github.com/".Length..] + "/releases/latest";
        var key = url.ToLowerInvariant();
        var cache = transport == null ? DirectRepos : InjectedRepos.GetValue(transport, _ => new());
        if (cache.Get(key) is { } hit) return decode(hit);
        var raw = await Share(key, transport, ct, async cancel =>
        {
            if (cache.Get(key) is { } previous) return previous;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.UserAgent.ParseAdd("OpenWT-GroundCrew/" + CrewUpdate.Current);
            using var res = await Send(transport ?? client, req, timeout.Token).ConfigureAwait(false);
            if (res.StatusCode != HttpStatusCode.OK) throw new IOException(res.StatusCode == HttpStatusCode.NotFound ? "未找到公开仓库或正式 Release" : "GitHub API 返回 " + (int)res.StatusCode);
            const int limit = 4 << 20;
            Require(res.Content.Headers.ContentLength is null or (> 0 and <= limit), "仓库响应为空或过大");
            await res.Content.LoadIntoBufferAsync(limit, timeout.Token).ConfigureAwait(false);
            byte[] bytes = await res.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            Require(bytes.Length is > 0 and <= limit && (res.Content.Headers.ContentLength ?? bytes.Length) == bytes.Length, "仓库响应不完整");
            return bytes;
        }).ConfigureAwait(false);
        var result = decode(raw);
        cache.Save(key, raw);
        return result;
    }
}
