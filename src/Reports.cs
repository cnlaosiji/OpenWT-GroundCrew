// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Wop;

internal static class Reports
{
    static readonly Regex Secrets=new(
        """(?im)(?:\b(?:authorization|proxy-authorization|cookie|set-cookie|(?:access|refresh|id|auth)[-_ ]?token|token|passwd|pwd|password|passphrase|api[-_ ]?key|secret|client_secret|session(?:id)?|signature|private[-_ ]?key|密码|口令|提取码|令牌)["']?\s*[:=]\s*|--(?:password|token|secret|api-key)\s+|\b(?:bearer|basic)\s+)[^\r\n]*|(?:github[-_]pat[-_]|gh[pousr]_|sk-)[a-z0-9_-]{8,}|eyJ[a-z0-9_-]+\.[a-z0-9_-]+\.[a-z0-9_-]+""",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    public static string Clean(string? text)
    {
        if(string.IsNullOrEmpty(text))return "";
        var value=Regex.Replace(text,@"(?i)-----BEGIN [^\r\n]*PRIVATE KEY-----[\s\S]*?(?:-----END [^\r\n]*PRIVATE KEY-----|\z)","[密钥已隐藏]");
        value=Regex.Replace(value,@"(?i)([a-z][a-z0-9+.-]*://)[^\s/@]+@","$1");
        value=Regex.Replace(value,@"(?i)(https?://[^\s?#]+)[?#][^\s]*","$1");
        value=Regex.Replace(value,@"(?im)(?:密码|口令|提取码|令牌|access_key|client_secret|x-api-key)\s*[:：=][^\r\n]*","[凭证已隐藏]");
        return Secrets.Replace(value,"[凭证已隐藏]");
    }
    public static bool Native(string title,string summary,string raw,Window? owner=null,bool confirm=false)
    {
        try
        {
            var win=new Window{Title=title,Width=Math.Min(570,SystemParameters.WorkArea.Width*.93),
                SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height*.9,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,
                Background=new SolidColorBrush(Color.FromRgb(21,31,43)),Foreground=Brushes.White};
            if(owner?.IsVisible==true){win.Owner=owner;win.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            var panel=new DockPanel{Margin=new Thickness(18)};
            win.Content=panel;
            var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
            Button ButtonFor(string label)=>new(){Content=label,Padding=new Thickness(13,5,13,5),Margin=new Thickness(4)};
            if(confirm){var yes=ButtonFor("确认");yes.Click+=(_,_)=>win.DialogResult=true;bottom.Children.Add(yes);}
            var close=ButtonFor(confirm?"取消 · Esc":"关闭 · Esc");
            close.IsCancel=true;close.IsDefault=true;bottom.Children.Add(close);
            var body=new StackPanel();
            panel.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            body.Children.Add(new TextBlock{Text=Clean(summary),FontSize=15,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)});
            var box=new TextBox{Text=Clean(raw),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=225,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=Brushes.Black,Foreground=Brushes.White,Padding=new Thickness(8)};
            var more=new StackPanel();
            var copy=ButtonFor("复制详情");
            copy.HorizontalAlignment=HorizontalAlignment.Left;
            copy.Click+=(_,_)=>{try{Clipboard.SetText(box.Text);copy.Content="已复制";}catch{box.Focus();box.SelectAll();copy.Content="复制失败，请按 Ctrl+C";}};
            more.Children.Add(copy);more.Children.Add(box);
            body.Children.Add(new Expander{Header="高级信息",Content=more,Foreground=Brushes.LightBlue});
            return win.ShowDialog()==true;
        }
        catch { MessageBox.Show("无法显示详情，请关闭后重新打开地勤站。",title);return false; }
    }
}

sealed partial class Shell
{
    string reportKey="", reportBody="", updateKey="", updateBody="";
    string UpdateReport(string description)
    {
        var safe=Reports.Clean(description);
        if(updateBody!=safe){updateBody=safe;updateKey=safe.Length==0?"":Guid.NewGuid().ToString("N");}
        return updateKey;
    }
    string RegisterReport(string safe)
    {
        reportBody=safe;
        return reportKey=Guid.NewGuid().ToString("N");
    }
    void ReportCommand(Command c)
    {
        if(c.Value!=null || c.On || string.IsNullOrEmpty(c.Id))return;
        bool update=c.Id==updateKey;
        if(!update && c.Id!=reportKey)return;
        string body=update?updateBody:reportBody;
        if(update && c.Action=="report-end"){updateKey=updateBody="";return;}
        if(c.Action=="report-end"){reportKey=reportBody="";return;}
        bool ok=false;
        try
        {
            if(web.CoreWebView2.Source==Page && IsActive && body.Length>0)
            { Clipboard.SetText(body);ok=true; }
        }
        catch { }
        Send(new{type="report-copy-result",id=c.Id,ok});
    }
}
