// SPDX-License-Identifier: GPL-3.0-only
#if STATION_ISOLATED
namespace Wop;
static class Isolation{
    public static void Check(string root){
        var expected=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","test","fixture"));
        Require(CI.Equals(root,expected)&&TextFile(Inside(root,"OpenWT.exe"),64).Trim()=="isolated-stub"&&
            TextFile(Inside(root,"station.fixture"),64).Trim()=="workspace","仅支持配套的模拟目录");
        var names=Directory.GetDirectories(Inside(root,"Offline263/Save")).Select(Path.GetFileName).OrderBy(x=>x).ToArray();
        Require(names.SequenceEqual(new[]{"local-test","other"}),"不能在测试版加入个人账号");
    }
}
#endif
