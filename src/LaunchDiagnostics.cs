// SPDX-License-Identifier: GPL-3.0-only
namespace Wop;

// Raw text is input only. All labels and exported events come from this vocabulary.
sealed partial class LaunchDiagnostics
{
    internal const string Log = "logs/launcher-263.log";
    const int Limit = 256 * 1024, Head = 192 * 1024;
    internal enum Phase { Prepare, Patch, Pair, Environment, Hangar, Saves, Mods, Cache, Client, Running }
    internal enum Mode { Manual, Start, History }
    enum Source { New, Missing, Unreadable, Empty, Incomplete, Unidentified }
    sealed record Issue(string Code,string Reason,string Next);
    static readonly Issue Generic = new("unknown","具体原因尚未确定。","关闭游戏和其他启动器后重试。仍失败时，请导出日志并反馈。");
    readonly List<string> events = [];
    readonly Mode mode;
    readonly string? root;
    readonly DateTimeOffset began=DateTimeOffset.Now;
    DateTimeOffset? loggedAt;
    long offset;
    byte[]? anchor;
    bool unsynced, header, generic, clipped, missingClient;
    Source source=Source.Missing;
    Issue? first;
    int? exit;
    string result="未完成";
    internal Phase Stage { get; set; }=Phase.Prepare;
    string StageName => Stage switch {
        Phase.Patch=>"综合补丁核验",Phase.Pair=>"陆战 AI 配套核验 · "+PairLocation,Phase.Environment=>"环境预检",
        Phase.Hangar=>"机库与离线环境预检",Phase.Saves=>"离线存档入口预检",Phase.Mods=>"模组预检",
        Phase.Cache=>"会话合成",Phase.Client=>"启动客户端",Phase.Running=>"游戏运行",_=>"启动准备"
    };
    string Action => mode switch { Mode.Manual=>"手动环境检查", Mode.Start=>"启动游戏", _=>"最近一次日志" };
    public LaunchDiagnostics(string? root,Mode mode)
    {
        this.root=root;this.mode=mode;
        if(root==null||mode==Mode.History)return;
        try {
            using var file=Open(root);
            offset=file.Length;anchor=Anchor(file,offset);
        }
        catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        catch(Exception e) when(e is not OutOfMemoryException){unsynced=true;}
    }
    static FileStream Open(string root)
    {
        CheckLocal(root);
        string file=Inside(root,Log);
        return new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    static byte[] Anchor(FileStream file,long end)
    {
        byte[] bytes=new byte[(int)Math.Min(end,64)];
        file.Position=end-bytes.Length;file.ReadExactly(bytes);
        return SHA256.HashData(bytes);
    }
    void Event(string message){if(events.Count<16&&!events.Contains(message))events.Add(message);}
    static readonly Regex BeginLine=new(
        @"^(?:(?<time>20[0-9]{2}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})?)\s+)?(?:(?<client>[0-9]+(?:\.[0-9]+){2,3})(?:\s+|$))?(?:(?<flag>--?check-?only|--?direct)(?:\s|$)|$)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static Issue? Known(string line)
    {
        // Only match a diagnostic in a known message position. A path, command,
        // chat line or arbitrary key/value containing a diagnostic is not evidence.
        foreach(string prefix in new[]{"机库、实验环境或网络隔离预检失败。","本地会话未通过检查。","SessionError:","RuntimeError:","Error:","Exception:","错误：","[ERROR]","[Error]","[!]","存档预检未完成，"})
            if(line.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))line=line[prefix.Length..].TrimStart();
        bool Has(string key)=>line.StartsWith(key,StringComparison.OrdinalIgnoreCase);
        if(Has("已有另一启动器正在运行")||Has("已有其他启动器"))return new("launcher-busy","另一个启动器仍在运行。","退出其他 OpenWT 启动器后重试。");
        if(Has("Client is busy")||Has("游戏、原版启动器或更新正在运行")||Has("端口已被占用")||Has("WinError 10048")||Has("address already in use"))
            return new("client-busy","客户端或本地服务正忙。","退出游戏和其他启动器，等更新结束后重试。");
        if(Has("检测到其他诊断或回滚任务")||Has("存在未完成的事务")||Has("recovery_required"))
            return new("pending","已有任务正在处理或等待恢复。","等待任务结束。如显示「恢复中断事务」，请先完成恢复。");
        if(Has("Windows Firewall must be enabled")||Has("Missing or inactive firewall rule")||Has("Unexpected firewall rule settings")||Has("防火墙规则缺失"))
            return new("firewall","离线环境的防火墙规则检查未通过。","在 Windows 安全中心检查防火墙状态，再用原版启动器复查离线规则。");
        if(Has("实验目录是链接")||Has("不支持链接路径")||Has("require physical client")||Has("require a physical executable"))
            return new("link","安装目录包含不受支持的链接。","请选择完整解压后的本地游戏目录。");
        if(Has("发行凭据校验失败")||Has("核心文件清单为空")||Has("Missing core ")||Has("Missing core:")||Has("Offline client executable is missing")||Has("runtime integrity")||Has("运行时已变化"))
            return new("core","核心文件缺失或校验未通过。","确认选择了完整的 OpenWT 目录，并用对应版本的原包核对文件。");
        if(Has("Unverified mode GUI source ")){
            var file=line.Contains("/respawn.nut",StringComparison.OrdinalIgnoreCase)?"（respawn.nut）":"";
            return new("mode-gui","游戏界面文件未通过校验"+file+"。","先停用相关界面或玩法模组，再检查游戏文件。");
        }
        if(Has("PermissionError")||Has("UnauthorizedAccessException")||Has("Access is denied")||Has("[WinError 5]")||Has("WinError 5]")||Has("UnauthorizedAccessException:")||Has("拒绝对路径")||Has("拒绝访问")||Has("权限不足"))
            return new("access","读取或写入文件时权限不足。","检查游戏目录的读写权限和安全软件拦截记录。");
        if(Has("[WinError 32]")||Has("WinError 32]")||Has("being used by another process")||Has("文件正由另一进程使用"))
            return new("file-busy","所需文件正在被占用。","关闭正在使用游戏文件的程序后重试。");
        if(Has("[WinError 112]")||Has("WinError 112]")||Has("No space left on device")||Has("磁盘空间不足"))
            return new("space","磁盘剩余空间不足。","检查游戏所在盘和系统盘的可用空间。");
        if(Regex.IsMatch(line,@"^有 [0-9]{1,8} 个模组资源缺失")||Has("模组资源缺失")||Has("模组资源与客户端版本不匹配")||Has("无法读取模组资源清单")||Has("模组冲突"))
            return new("mod","模组资源缺失或不兼容。","在模组管理中检查冲突，停用相关模组后重试。");
        if(Has("Lab profile in use")||Has("存档目录元数据变化")||Has("存档目录的文件元数据发生了变化"))
            return new("profile-busy","本地会话目录正在使用或发生变化。","先退出其他会话和同步任务，保留现有存档后重试。");
        if(Has("ModuleNotFoundError")||Has("ImportError:")||Has("请使用当前游戏目录附带的 Python")||Has("运行环境已更改"))
            return new("runtime","游戏运行组件缺失或版本不符。","检查游戏自带的运行环境是否完整。");
        if(Has("FileNotFoundError")||Has("DirectoryNotFoundException")||Has("系统找不到指定的文件")||Has("[WinError 2]")||Has("WinError 2]")||Has("Cannot find path"))
            return new("missing","找不到所需的文件或目录。","检查游戏目录是否选对、原包是否完整解压。");
        if(Has("陆战 AI 配套校验未通过")||Has("现有陆战 AI 与综合补丁不匹配")||Has("已保留现有陆战 AI"))
            return new("pair","陆战 AI 配套未通过核验。","请用原配套启动器检查模组和补丁版本。");
        if(Has("补丁构建不匹配")||Has("补丁与本机")||Has("补丁安装记录异常")||Has("补丁工具校验失败"))
            return new("patch","补丁与本机文件不匹配。","在「游戏版本补丁」刷新本地状态，核对适用版本。");
        return null;
    }

    void Consume(string text,bool requireHeader=false)
    {
        using var lines=new StringReader(text);
        while(lines.ReadLine() is string raw){
            string line=raw.TrimStart('\uFEFF',' ','\t');
            if(line.Length==0)continue;
            var begin=BeginLine.Match(line);
            if(begin.Success && (begin.Groups["flag"].Success||begin.Groups["time"].Success&&begin.Groups["client"].Success)){
                bool hasTime=DateTimeOffset.TryParse(begin.Groups["time"].Value,out var stamp);
                if(unsynced&&(!hasTime||stamp.UtcDateTime<began.UtcDateTime.AddSeconds(-1)||stamp.UtcDateTime>DateTime.UtcNow.AddSeconds(2)))continue;
                unsynced=false;header=true;loggedAt=hasTime?stamp:null;
                events.Clear();first=null;generic=false;exit=null;
                Stage=Phase.Environment;
                if(mode==Mode.History)Recognized=begin.Groups["client"].Value=="2.63.0.32";
                Event(!begin.Groups["flag"].Success||begin.Groups["flag"].Value.Contains("direct",StringComparison.OrdinalIgnoreCase)?"Direct":"CheckOnly");
                line=line[begin.Length..].TrimStart();
            }
            if(unsynced || requireHeader&&!header)continue;
            if(line.StartsWith('+')||line.StartsWith("所在位置")||line.StartsWith("At ")||
                line.StartsWith("CategoryInfo")||line.StartsWith("FullyQualifiedErrorId")||
                line.StartsWith("File \"")||line.StartsWith("Traceback "))continue;
            if(first==null){
                if(line.Contains("机库、实验环境或网络隔离预检失败")){Stage=Phase.Hangar;generic=true;Event("机库、实验环境或网络隔离预检失败");}
                if(line.Contains("存档预检未完成")){Stage=Phase.Saves;generic=true;Event("存档入口预检未完成");}
                if(line.Contains("离线存档入口预检通过")){Stage=Phase.Mods;Event("离线存档入口预检通过");}
                if(line.Contains("模组预检通过")){Stage=Phase.Cache;Event("模组预检通过");}
                if(line.Contains("已复用合成缓存")||line.Contains("已完成会话合成")){Stage=Phase.Client;Event("会话资源就绪");}
                if(line.Contains("实验客户端已启动")){Stage=Phase.Running;Event("客户端已启动");}
                if(line.Contains("本地会话未通过检查")){generic=true;Event("本地会话未通过检查");}
                first=Known(line);
                if(first!=null)Event(first.Reason);
            }
            var end=Regex.Match(line,@"(?:^|\s)Exit ([0-9]{1,3})\s*\z",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
            if(end.Success&&int.TryParse(end.Groups[1].Value,out var code)&&code<=255)exit=code;
        }
    }
    void Read(bool historical)
    {
        if(root==null)return;
        try{
            using var f=Open(root);
            long end=f.Length;
            if(historical){offset=Math.Max(0,end-Limit);clipped=offset>0;}
            else if(end<offset || (anchor!=null&&!Anchor(f,offset).SequenceEqual(anchor))){offset=0;unsynced=true;}
            if(end==offset){source=Source.Empty;return;}
            void Block(long start,int len,bool skip=false){
                byte[] b=new byte[len];
                f.Position=start;f.ReadExactly(b);
                int from=skip?Array.IndexOf(b,(byte)10)+1:0;
                if(skip&&from==0)return;
                if(b.AsSpan(from).Contains((byte)0))throw new InvalidDataException();
                Consume(new UTF8Encoding(false,true).GetString(b,from,b.Length-from),historical);
            }
            if(end-offset<=Limit)Block(offset,(int)(end-offset),historical&&clipped);
            else{
                clipped=true;
                f.Position=offset;
                byte[] b=new byte[Head];f.ReadExactly(b);
                int n=Array.LastIndexOf(b,(byte)10);
                if(b.AsSpan().Contains((byte)0))throw new InvalidDataException();
                if(n>=0)Consume(new UTF8Encoding(false,true).GetString(b,0,n));
                Block(end-(Limit-Head),Limit-Head,true);
            }
            source=unsynced||historical&&!header?Source.Unidentified:clipped?Source.Incomplete:Source.New;
        }
        catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
        catch(Exception e) when(e is not OutOfMemoryException){source=Source.Unreadable;}
    }
    string[] missingPairFiles=[];
    internal bool Recognized {get;set;}
    internal string Complete(int code,bool hadClient=false,bool noClient=false)
    {
        Read(false);
        exit=code;result=code==0&&!noClient?"完成":"失败";
        if(hadClient){Stage=Phase.Running;first=null;generic=false;}
        missingClient=noClient&&code==0;
        return Message();
    }
    internal string Failed(Exception ex)
    {
        result="失败";
        if(ex is ModGateProblem problem)first=new("mod-review",problem.Message,"请在模组管理核对当前组合后重试。");
        if(ex is System.ComponentModel.Win32Exception win){
            first=win.NativeErrorCode switch{
                2 or 3=>Known("FileNotFoundError"),5=>Known("PermissionError"),32=>Known("WinError 32]"),_=>null
            };
        }
        if(Stage==Phase.Pair)
        {
            first??=ex switch
            {
                UnauthorizedAccessException => Known("PermissionError"),
                FileNotFoundException or DirectoryNotFoundException => Known("FileNotFoundError"),
                IOException when (ex.HResult & 0xffff) is 32 or 33 => Known("WinError 32]"),
                IOException when (ex.HResult & 0xffff)==5 => Known("PermissionError"),
                IOException when (ex.HResult & 0xffff)==112 => Known("WinError 112]"),
                _ => null
            };
        }
        if(ex is Fixes.Refusal { BaselineDetail: { } detail })
            first=new("patch-baseline",detail,"处理后请在「游戏版本补丁」刷新本地状态。");
        first??=Known(ex.Message);
        if(Stage==Phase.Pair){
            missingPairFiles=EnvironmentCheck.Missing(root);
            if((first?.Code=="missing" || Part==PairPart.Identity && first?.Code is (null or "pair")) && missingPairFiles.Length>0){
                var item=missingPairFiles.FirstOrDefault(p=>p is EnvironmentCheck.Receipt or EnvironmentCheck.Intent or EnvironmentCheck.Registry)??missingPairFiles[0];
                first=new("pair-missing","检查时未找到 "+EnvironmentCheck.Label(item)+"。","点「尝试修复环境」核对其他文件。");
            }
        }
        if(Stage==Phase.Pair && (first==null || first.Code is "pair" or "patch")) first=PairFailure(ex);
        if(first==null && Stage==Phase.Patch)first=new("patch-check","综合补丁未通过启动前检查，具体原因尚未确定。","请到「游戏版本补丁」刷新状态，核对安装记录。");
        return Message();
    }
    string Message()
    {
        var issue=first??Generic;
        string title=mode==Mode.Manual?"环境检查未通过":Stage==Phase.Running?"游戏异常退出":"OpenWT 启动失败";
        if(missingClient)title="未检测到客户端启动";
        string why=first==null&&generic?"本地会话未通过检查，原因尚未确定。":issue.Reason;
        if(Stage==Phase.Pair) return $"{title} · {PairLocation}\n{why}\n{Versions}\n{issue.Next}";
        return $"{title} · {StageName}"+(exit.HasValue?$"（退出码 {exit}）":"")+$"\n{why}\n{issue.Next}\n日志位置　游戏目录\\logs\\launcher-263.log";
    }
    internal static string Preview(string text,int exitCode)
    {
        var d=new LaunchDiagnostics(null,Mode.Manual){Stage=Phase.Environment,exit=exitCode};
        d.Consume(text);d.exit=exitCode;
        return exitCode==0?"OpenWT 环境检查通过。":d.Message();
    }
    string Availability=>source switch{
        Source.New=>"已提取本次记录",Source.Missing=>"未找到日志",Source.Empty=>"没有新增日志",
        Source.Incomplete=>"仅分析有限片段",Source.Unidentified=>"没有可确认的近期记录",_=>"日志不可读或格式不支持"
    };
    internal bool HasLog=>source is Source.New or Source.Incomplete;
    internal string SourceStatus=>Stage==Phase.Pair?"地勤站启动前检查":Availability;
    internal static LaunchDiagnostics History(string root)
    {
        var d=new LaunchDiagnostics(root,Mode.History);
        d.Read(true);
        d.result=d.exit==0?"完成":d.exit.HasValue||d.first!=null||d.generic?"失败":"未确认";
        return d;
    }
    internal static string ExportText(string root)=>History(root).Render();
    internal string Render()
    {
        var sb=new StringBuilder();
        sb.AppendLine("OpenWT 地勤站 · 脱敏诊断");
        sb.AppendLine("地勤站版本  "+CrewUpdate.Current);
        sb.AppendLine(Recognized?"OpenWT 1.0.2 · 客户端 2.63.0.32":"OpenWT 版本未确认");
        sb.AppendLine("Windows 内核版本  "+Environment.OSVersion.Version.ToString(3));
        sb.AppendLine("导出时间  "+DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"));
        sb.AppendLine(Stage==Phase.Pair ? "来源  地勤站启动前检查 · 尚未调用游戏入口" : "来源  "+Log+" · "+Availability);
        sb.AppendLine("操作  "+Action);
        if(loggedAt.HasValue||mode!=Mode.History)sb.AppendLine("检查时间  "+(loggedAt??began).ToString("yyyy-MM-dd HH:mm:ss zzz"));
        sb.AppendLine("阶段  "+StageName);
        if(Stage==Phase.Pair) { sb.AppendLine(Versions); sb.AppendLine(PairSummary); }
        foreach(var item in missingPairFiles)sb.AppendLine("检查时未找到 "+item);
        sb.AppendLine("结果  "+result);
        if(exit.HasValue)sb.AppendLine("退出码  "+exit.Value);
        if(missingClient)sb.AppendLine("未检测到客户端启动");
        foreach(var item in events)sb.AppendLine("· "+item);
        if(result!="完成"){
            sb.AppendLine("诊断  "+(first??Generic).Code+" · "+(first??Generic).Reason);
            sb.AppendLine("建议  "+(first??Generic).Next);
        }
        return sb.ToString();
    }
    static void CheckLocal(string path)
    {
        Require(Path.IsPathFullyQualified(path)&&Path.GetPathRoot(path)?.Length==3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&
            !path[2..].Contains(':')&&new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable,"请选择本地磁盘");
        string part=Path.GetPathRoot(path)!;
        Plain(part);
        foreach(var name in Path.GetFullPath(path)[part.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){
            part=Path.Combine(part,name);Plain(part);
        }
    }
    internal static void SaveNew(string path,string text)
    {
        Require(path.EndsWith(".txt",StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(path).Length>4&&text.Length<=16384,"请选择新的 TXT 文件");
        CheckLocal(Path.GetDirectoryName(path)!);
        Relative(Path.GetFileName(path));
        using var file=File.Open(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        file.Write(new UTF8Encoding(false).GetBytes(text));file.Flush(true);
    }
}
sealed class LaunchProblem(string message):IOException(message);
