// SPDX-License-Identifier: GPL-3.0-only
using Microsoft.Win32;

namespace Wop;

sealed partial class Shell
{
    async Task ExportDiagnostics(Command c,string[]? drop)
    {
        void Reply(bool ok,string message)=>Send(new {type="diagnostic-result",ok,message});
        if(c.Id!=null||c.Value!=null||c.On||drop!=null){Reply(false,"导出请求无效，请重新打开设置。");return;}
        if(busy||writing||phase=="arming"||smokeResult!=null||prompt!=null){Reply(false,"正在处理其他任务，请稍后导出。");return;}
#if STATION_ISOLATED || CATALOG_TEST || GROUND_LAB
        Reply(false,"隔离模式不打开文件选择窗口。");
        await Task.CompletedTask;
#else
        var ctx=open;
        if(ctx==null){Reply(false,"请先选择 OpenWT 游戏目录。");return;}
        busy=true;
        try{
            if(ctx.OfficialBusy||launch!=null){Reply(false,"游戏或启动器正忙，请稍后导出。");return;}
            var diag=ctx.Recent??await Task.Run(()=>LaunchDiagnostics.History(ctx.Root));
            diag.Recognized=Fixes.Supported(ctx);
            var picker=new SaveFileDialog {
                Title="导出脱敏日志", FileName="GroundCrew-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",
                Filter="脱敏诊断文本 (*.txt)|*.txt",DefaultExt=".txt",AddExtension=true,
                CheckPathExists=true,OverwritePrompt=false,AddToRecent=false,DereferenceLinks=false
            };
            if(!IsLoaded || picker.ShowDialog(this)!=true){Reply(false,"已取消导出。");return;}
            string path=picker.FileName;
            if(path.StartsWith(Path.TrimEndingDirectorySeparator(ctx.Root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)){
                Reply(false,"请选择游戏目录以外的位置。");return;
            }
            if(ctx.OfficialBusy){Reply(false,"游戏或启动器正忙，请稍后导出。");return;}
            var text=diag.Render()+ctx.EnvironmentLog();
            writing=true;
            await Task.Run(()=>LaunchDiagnostics.SaveNew(path,text));
            Reply(true,diag.HasLog?"脱敏日志已保存到所选位置。":diag.SourceStatus+"，已保存诊断摘要。");
        }
        catch(UnauthorizedAccessException){Reply(false,"无写入权限，请换一个本地文件夹。");}
        catch(IOException ex) when((ex.HResult & 0xffff) is 80 or 183){Reply(false,"文件已存在，请换个文件名。");}
        catch(Exception){Reply(false,"导出失败，请在本地文件夹新建 TXT 文件。");}
        finally{writing=false;busy=false;}
#endif
    }
}
