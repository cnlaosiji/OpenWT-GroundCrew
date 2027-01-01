// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;
internal static class CrewUpdate
{
    public const string Current="0.7.10";
    public static bool Bound=>Key.Length>0;
    public const string Key="""
-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEl8y5FA7lAnN63mSmOQl0rNiesVhf
3LLcN2J712xhZKWWoPKs/UnarYQypPlNFnOPie3RgaieH+IDoXRLJvjRuQ==
-----END PUBLIC KEY-----
""";
    static int Main(string[] args)
    {
        try { FeedFiles.Run(args);return 0; }
        catch (Exception e) { Console.Error.WriteLine("处理失败，检查文件、参数、签名及公告编号。"+e.GetType().Name);return 1; }
    }
}

