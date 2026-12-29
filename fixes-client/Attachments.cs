// SPDX-License-Identifier: GPL-3.0-only
using System.Net;
using System.Text.Json;
using System.Text;
using System.Text.Json.Nodes;
using static GroundCrew.Publisher.FixesContract;

sealed class Refusal(string code, string? detail = null) : Exception(detail ?? Explain(code))
{
    public string Code => code;
    static string Explain(string code) => code.Split(':')[0] switch {
        "arguments" => "参数错误。请查看 API.md，写入需先预览并明确确认。",
        "wrong_root" or "root" => "请选择本地 OpenWT 根目录，目录内应有 OpenWT.exe、work 和 manifests。",
        "wrong_build" or "baseline" => "本体文件或构建不匹配。仅支持 OpenWT 1.0.2 构建 " + Build + "。",
        "runtime" => "游戏内置 Python 文件缺失或不匹配，请核对原版运行时。",
        "unsafe_path" => "检测到不安全路径或链接，请选择本地原始目录。",
        "busy" or "foreign_lock" => "游戏、挂载或其他更新正在占用文件，请关闭游戏并等待操作完成。",
        "recovery_required" => "上次操作中断，请先选择「恢复中断」。",
        "stale_preview" => "状态已变化，请重新预览。",
        "bridge_changed" => "火控布局已变化。请恢复到操作前的火控布局，再重新检查。",
        "bridge_layout" => "会话文件不符合已验证的原版或火控布局，已保留现场。",
        "schema_downgrade" => "不能从新版补丁协议切回旧协议。",
        "dependency" => "本机依赖文件与所需原件不匹配，请检查本体版本及文件状态。",
        "downgrade" => "已安装更高版本，不能覆盖为旧版。",
        "version_conflict" => "同版本附件与本机安装记录不一致，已停止。",
        "metadata_conflict" => "本机补丁签名材料丢失或损坏，请保留现场。",
        "unsupported_version" => "补丁版本号无效或早于 0.1.1。",
        "signature" => "签名无效，请重新获取完整的正式附件。",
        "update_tool" => "签名有效，但索引不属于本工具支持的版本。请更新补丁工具。",
        "package" => "数据包校验失败，请重新获取原始 ZIP。",
        "attachments" => "附件缺失或无法读取。请将索引、签名、数据 ZIP 原样放在同一文件夹。",
        "network" => "无法取得正式附件，请检查网络或选择本地签名附件。",
        "internal" => "工具内置文件校验失败，请重新获取完整工具。",
        "timeout" or "adapter" => "补丁进程未正常完成。请重新检查状态，保留备份与事务记录。",
        _ => "本地文件、回执或备份异常。请保留现场，勿强制覆盖。"
    };
}

static class Assets
{
    public const string AdapterHash = "7c621566cc4251df8a4cf39d723bb7c1bb0063677d0e6a16417ee2624e38eddf";
    public const string BridgeHash="dbb21d58b4e66ac1122d83f703468118c0c9dc3cfcd6f91c1440b400b1198eac";
    public static readonly byte[] Bridge=Read("bridge.json",BridgeHash);
    public const string PolicyHash = "a50254086c25f7f25472db9809fb9095aefc77861e7621bdbfeae5a3e1b539ac";
    public static readonly byte[] Policy = Read("targets.lock",PolicyHash);
    public const string RuntimeHash = "861271aa1f034b8e485455f4d0423459f5c3b4a921aa9b26813f373803b3ac61";
    public static readonly byte[] Script = Read("trusted.py", AdapterHash);
    public static readonly string Runtime = Encoding.UTF8.GetString(Read("runtime.lock", RuntimeHash));
    public static readonly string Key = Encoding.ASCII.GetString(Read("catalog.pem", null));

    static byte[] Read(string name, string? expected)
    {
        using var stream = typeof(Assets).Assembly.GetManifestResourceStream(name) ?? throw new Refusal("internal");
        using var data = new MemoryStream();
        stream.CopyTo(data);
        byte[] bytes = data.ToArray();
        if (expected != null && Hash(bytes) != expected) throw new Refusal("internal");
        return bytes;
    }
    public static void Verify()
    {
        using var key = Public(Key, ProductionPin);
        var approved=JsonSerializer.Deserialize<Dictionary<string,string>>(Read("targets.json","5e0d8c7af4f9ff7228322406e72867368060fbdbdc464282dd2cf058db65ca47"))!;
        if(approved.Count!=Allowed.Count || !approved.All(p=>Allowed.TryGetValue(p.Key,out var src) && p.Value==src.hash))
            throw new Refusal("internal");
        Read("LICENSE", "bfde1fd94c3b17b89fbbfa6321660c8284f631bf126db1e0a32c897944a842db");
        Read("OPENWT-NOTICE.txt", "3b76d6e6bb4e75b4ed308519687a7d6f8fcc02cbee6779bc2e7629a1f1fd16d2");
    }
}

sealed record Attachments(byte[] Raw, byte[] Signature, byte[] Package, Catalog Meta)
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, UseDefaultCredentials = false });
    static async Task<byte[]> Download(string name, int max)
    {
        var uri = new Uri(BaseUrl + name);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = timeout.Token;
        for (int i = 0; i < 5; i++) {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("OpenWT-Fixes/" + Target);
            request.Headers.CacheControl = new() { NoCache = true };
            using var res = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)res.StatusCode is 301 or 302 or 303 or 307 or 308) {
                if (res.Headers.Location is not { IsAbsoluteUri: true } next ||
                    next.Scheme != "https" || !next.IsDefaultPort || next.UserInfo != "" || next.Fragment != "" ||
                    next.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new Refusal("network");
                uri = next;
                continue;
            }
            if (res.StatusCode != HttpStatusCode.OK || res.Content.Headers.ContentLength > max) throw new Refusal("network");
            using var body = await res.Content.ReadAsStreamAsync(ct);
            byte[] buf = new byte[max+1];
            int count = await body.ReadAtLeastAsync(buf, buf.Length, false, ct);
            if (count == 0 || count > max) throw new Refusal("network");
            return buf[..count];
        }
        throw new Refusal("network");
    }

    public static Attachments Load(string? dir)
    {
        byte[] Get(string name, int limit)
        {
            try {
                return dir == null ? Download(name, limit).GetAwaiter().GetResult() :
                    Adapter.ReadLocal(Path.Combine(dir, name), limit, "attachments");
            } catch (Refusal) { throw; }
            catch { throw new Refusal(dir == null ? "network" : "attachments"); }
        }
        byte[] raw = Get(GroundCrew.Publisher.FixesContract.Index, 65536), sig = Get(GroundCrew.Publisher.FixesContract.Index + ".sig", 1024);
        var meta = VerifyIndex(raw, sig);
        if (dir == null && meta.Version != Target) throw new Refusal("update_tool");
        var package = Get(Zip, 1 << 20);
        try { VerifyPackage(package, meta); }
        catch { throw new Refusal("package"); }
        return new(raw, sig, package, meta);
    }

    public byte[] Bundle => JsonSerializer.SerializeToUtf8Bytes(new[] { Raw, Signature, Package });

    // No locally stored digest is itself a trust anchor. Every referenced release
    // must be independently signed, including both sides of an interrupted upgrade.
    static byte[] ReadStored(string root, string key)
    {
        if (!Digest(key)) throw new Refusal("metadata_conflict");
        try {
            string path = Path.Combine(root, "work", Id, key+".bundle");
            byte[] encoded = Adapter.ReadLocal(path, 2<<20, "metadata_conflict");
            byte[][] parts = JsonSerializer.Deserialize<byte[][]>(encoded)!;
            if (parts.Length != 3 || Hash(parts[0]) != key || parts[2].Length > 1<<20 ||
                !JsonSerializer.SerializeToUtf8Bytes(parts).AsSpan().SequenceEqual(encoded))
                throw new InvalidDataException();
            var meta = VerifyIndex(parts[0], parts[1]);
            if (meta.Version == Target) throw new InvalidDataException();
            VerifyPackage(parts[2], meta);
            return encoded;
        } catch { throw new Refusal("metadata_conflict"); }
    }

    public static byte[] Context(string root, Attachments? candidate, string op)
    {
        var known = new Dictionary<string,byte[]>();
        void Reference(string file, params string[] fields)
        {
            if (!File.Exists(file)) return;
            // References are only hints. The adapter checks exact receipt and
            // journal bytes under the game mutex and rejects changed/missing data.
            try {
                byte[] raw = Adapter.ReadLocal(file, 8192, "receipt_conflict");
                using var d = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties=false, MaxDepth=4 });
                var obj=d.RootElement;
                if (obj.ValueKind!=JsonValueKind.Object || !obj.TryGetProperty("owner",out var owner) ||
                    owner.ValueKind!=JsonValueKind.String || owner.GetString()!=Id) return;
                foreach(var field in fields)
                    if (obj.TryGetProperty(field,out var value) && value.ValueKind==JsonValueKind.String &&
                        value.GetString() is string key && Digest(key) && !known.ContainsKey(key))
                        known.Add(key,ReadStored(root,key));
            } catch(JsonException) { /* trusted.py rejects the noncanonical record */ }
        }
        var journal=Path.Combine(root,"work","release-263.lock");
        if (op=="recover") Reference(journal,"prior","next");
        if (!File.Exists(journal) || op=="recover") Reference(Path.Combine(root,"work",Id,"installed.json"),"catalog");
        using var key=Public(Assets.Key,ProductionPin);
        return JsonSerializer.SerializeToUtf8Bytes(new {
            known, candidate=candidate?.Bundle, policy=Assets.Policy, bridge=Assets.Bridge,
            spki=key.ExportSubjectPublicKeyInfo(), pin=ProductionPin
        });
    }

    public void Describe(JsonObject result)
    {
        result["id"] = Id;
        result["version"] = Meta.Version;
        result["installedVersion"] ??= "";
        result["buildId"] = Build;
        result["notes"] = Meta.Notes;
        result["verified"] = true;
        result["sha256"] = Meta.Digest;
        result["schema"] = Meta.Schema;
        result["minLauncherVersion"] = Meta.Schema==2 ? ToolVersion : "";
        result["targets"] = JsonSerializer.SerializeToNode(Meta.Targets);
        result["catalogSha256"] = Hash(Raw);
    }
}
