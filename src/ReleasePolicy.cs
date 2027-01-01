using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Wop;

// Shared by the desktop client and the read-only integration verifier.
sealed record CrewRelease(string Channel, string Version, string Url, long Size, string Sha256, string Notes)
{
    public const string Repo = "https://github.com/cnlaosiji/OpenWT-GroundCrew";
    public const int MaxJson = 65536;
    public static string Index(string channel) => channel switch
    {
        "stable" => Repo + "/releases/latest/download/latest.json",
        "beta" => "https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew/main/downloads/beta.json",
        _ => throw new InvalidDataException("更新通道无效")
    };

    static void Expect(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
    public static byte[] Bounded(string file, int cap)
    {
        using var f = File.OpenRead(file);
        Expect(f.Length > 0 && f.Length <= cap, "文件大小异常");
        var bytes = new byte[(int)f.Length]; f.ReadExactly(bytes); return bytes;
    }
    public static CrewRelease Verify(string pem, byte[] raw, byte[] signature, string channel, string current)
    {
        VerifySignature(pem, raw, signature);
        return Decode(raw, channel, current);
    }
    public static void VerifySignature(string pem, byte[] raw, byte[] signature)
    {
        Expect(raw.Length is > 0 and <= MaxJson && signature.Length is >= 88 and <= 90, "清单或签名长度无效");
        Expect(!raw.AsSpan().StartsWith(Encoding.UTF8.Preamble), "清单请使用无 BOM 的 UTF-8");
        string text = Encoding.ASCII.GetString(signature);
        Expect(Regex.IsMatch(text, @"\A[A-Za-z0-9+/]{86}==(\r?\n)?\z"), "签名需为标准 Base64");
        byte[] sig = Convert.FromBase64String(text);
        Expect(Convert.ToBase64String(sig) == text.TrimEnd('\r', '\n'), "签名编码无效");
        using var key = ECDsa.Create();
        var block = PemEncoding.Find(pem);
        Expect(pem[block.Label] == "PUBLIC KEY" && pem[block.Location] == pem.Trim(), "需要单一 SPKI 公钥");
        var der = Convert.FromBase64String(pem[block.Base64Data]);
        key.ImportSubjectPublicKeyInfo(der, out var count);
        Expect(count == der.Length && key.ExportParameters(false).Curve.Oid.Value == "1.2.840.10045.3.1.7", "仅接受 P-256 公钥");
        Expect(key.VerifyData(raw, sig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation), "发行签名不匹配，已拒绝更新");
    }
    static CrewRelease Decode(byte[] raw, string channel, string current)
    {
        using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { MaxDepth = 3 });
        var root = doc.RootElement;
        string[] fields = ["schema", "product", "channel", "version", "url", "size", "sha256", "notes"];
        Expect(root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == fields.Length &&
               fields.All(name => root.TryGetProperty(name, out _)), "清单字段缺失、重复或未知");
        string Get(string k) => root.GetProperty(k).GetString() ?? throw new InvalidDataException("缺少 " + k);
        Expect(root.GetProperty("schema").GetInt32() == 1 && Get("product") == "OpenWT-GroundCrew", "产品或清单版本不匹配");
        Expect(channel is "stable" or "beta" && Get("channel") == channel, "更新通道不匹配");
        string v = Get("version");
        static bool Valid(string s) => Regex.IsMatch(s, @"\A(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z") &&
            s.Split('.').All(x => int.Parse(x) <= 65534);
        Expect(Valid(v) && Valid(current), "需要三段数字版本");
        Expect(new System.Version(v) >= new System.Version(current), "已拒绝旧版本");
        var tag = (channel == "beta" ? "beta-v" : "v") + v;
        Expect(Get("url") == Repo + "/releases/download/" + tag + "/OpenWTLauncher.exe", "附件地址与仓库、通道或版本不一致");
        long size = root.GetProperty("size").GetInt64();
        Expect(size is > 0 and <= 268435456 && Regex.IsMatch(Get("sha256"), @"\A[0-9a-f]{64}\z"), "附件大小或 SHA-256 格式无效");
        Expect(Get("notes").Length <= 16000, "更新说明过长");
        return new(channel, v, Get("url"), size, Get("sha256"), Get("notes"));
    }

    public void VerifyProduct(string path)
    {
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
        Expect(info.ProductVersion == Version + (Channel == "beta" ? "-beta" : ""), "启动器通道或产品版本不匹配");
        Expect(info.FileVersion == Version + ".0" && info.ProductName == "OpenWT GroundCrew", "启动器产品或文件版本不匹配");
    }
    public void VerifyAsset(Stream file, string current)
    {
        Expect(new System.Version(Version) > new System.Version(current), "同版或旧版禁止安装");
        VerifyContent(file);
    }
    internal void VerifyContent(Stream file)
    {
        Expect(file.Length == Size, "附件长度不符");
        file.Position = 0;
        Expect(Convert.ToHexStringLower(SHA256.HashData(file)) == Sha256, "附件 SHA-256 不匹配，已拦截");
    }
}
