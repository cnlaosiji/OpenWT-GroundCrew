// SPDX-License-Identifier: GPL-3.0-only
using Microsoft.Win32;
using System.Windows;

namespace Wop;

sealed partial class Shell
{
    internal static void WriteCreatorKit(string destination)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(destination))!;
        Plain(folder);
        Plain(destination);
        Require(!File.Exists(destination)&&!Directory.Exists(destination),"文件已存在，请选择另一个名称。");
        var tmp=Inside(folder,".gc-kit-"+Guid.NewGuid().ToString("N")+".part");
        using var kit=typeof(Shell).Assembly.GetManifestResourceStream("groundcrew.creator.zip")??throw new InvalidDataException("本构建缺少开发套件");
        bool created=false;
        try{
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                kit.CopyTo(file);
                file.Flush(true);
            }
            File.Move(tmp,destination,false);
            created=false;
        }finally{
            if(created)try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    void ExportCreatorKit()
    {
        var picker=new SaveFileDialog {Title="导出模组开发套件",Filter="开发套件 ZIP|*.zip",DefaultExt=".zip",AddExtension=true,
            FileName="GroundCrew-Creator-Kit-1.0.0.zip",OverwritePrompt=false};
        if(picker.ShowDialog(this)!=true)return;
        try{
            Require(Path.GetExtension(picker.FileName).Equals(".zip",StringComparison.OrdinalIgnoreCase),"请将套件保存为 ZIP 文件。");
            WriteCreatorKit(picker.FileName);
            MessageBox.Show(this,"已导出开发套件。解压后从 README.md 开始。\n\n"+picker.FileName,"导出完成",MessageBoxButton.OK,MessageBoxImage.Information);
        }catch(Exception e)when(e is InvalidDataException or IOException or UnauthorizedAccessException){
            MessageBox.Show(this,e.Message,"导出未完成",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
