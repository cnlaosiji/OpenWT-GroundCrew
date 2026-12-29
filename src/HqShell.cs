// SPDX-License-Identifier: GPL-3.0-only
using Microsoft.Win32;
namespace Wop;

sealed partial class Shell
{
    async Task<string?> ResourceAction(OpenWt ctx, Command c,string? dropped=null)
    {
        void Report(string label, int percent) => Progress(label, percent);
        var hq = ctx.Hq;
        Require(c.Action is "hqScan" or "hqPick" or "hqClear" or "hqRecover", HqService.ReadOnly);
        try
        {
            if (c.Action == "hqRecover")
            {
                Require(hq.Pending(ctx) && HqService.Recoverable(ctx.Root), "没有可恢复的高清资源事务");
                if (await Ask("恢复高清资源包", "继续处理上次中断的事务。", ["确认恢复"]) != 0) return null;
                Progress("恢复高清资源"); await hq.Recover(ctx, Report);
                await ctx.Refresh(); await ctx.Station.Refresh(ctx); return "已恢复";
            }
            if (c.Action == "hqPick")
            {
                Require(hq.Backend != null, "资源工具未接入"); ctx.Available();
                if(dropped==null){
                var picker = new OpenFileDialog { Title = "选择高清包预检", Filter = "本地资源包|*.zip", Multiselect = false, CheckFileExists = true };
                if (picker.ShowDialog(this) != true) return null;
                dropped=picker.FileName;
                }
                hq.Select(dropped);
            }
            if (c.Action == "hqClear") hq.Select(null);
            Progress("检查高清资源包"); await hq.Scan(ctx, Report);
            if (c.Action == "hqPick") await Ask("只读预检", await hq.Preview(ctx, Report), []);
            return null;
        }
        catch(Exception e)when(dropped!=null && e is IOException or InvalidDataException){throw new IOException("高清包仅支持只读预检。"+e.Message,e);}
        finally { state = ctx.Info(); }
    }
}
