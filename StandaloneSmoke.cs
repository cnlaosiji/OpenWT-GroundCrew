#if DEBUG
namespace Wop;

sealed partial class Shell
{
    // Preview only. Exercise the same WebView bridge as a user who cancels
    // at the last step. Never accept an install action in the smoke test.
    async Task SmokeStandalone(OpenWt ctx)
    {
        var zip = Path.Combine(Path.GetDirectoryName(ctx.Root)!, "source.zip");
        Require(Path.GetFileName(ctx.Root) == "fresh" && !Directory.EnumerateFileSystemEntries(ctx.At("Offline263/Save")).Any(), "需要隔离副本");
        var flow = StandaloneUpdate(ctx, zip);
        async Task Answer(string expected, int index, string? capture = null)
        {
            for (var n = 0; n < 500; n++)
            {
                if (flow.IsCompleted) { await flow; throw new IOException("预览意外结束"); }
                var title = Parse<string>(await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('dialog[open] h3')?.textContent || ''"));
                if (title.Contains(expected))
                {
                    await Task.Delay(180);
                    if (capture != null) await Capture(capture);
                    await web.CoreWebView2.ExecuteScriptAsync($"document.querySelector('dialog[open] button[data-action=\"answer:{index}\"]')?.click() ?? 'sent'");
                    await Task.Delay(180);
                    return;
                }
                await Task.Delay(100);
            }
            throw new IOException("未看到 " + expected);
        }
        await Answer("安装预览", 0, "standalone");
        await Answer("更新日志", -1, "changes");
        await Answer("安装预览", 1);
        await Answer("文件变更", -1, "paths");
        await Answer("安装预览", 2);
        await Answer("最后确认", -1, "confirm");
        await flow.WaitAsync(TimeSpan.FromSeconds(5));
        Require(!Standalone.Pending(ctx) && !Standalone.CanRestore(ctx), "取消操作产生了事务");
    }
}
#endif
