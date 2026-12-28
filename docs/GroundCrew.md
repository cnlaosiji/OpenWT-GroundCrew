# OpenWT 地勤站 0.4.0

OpenWT GroundCrew 是独立维护的第三方社区项目。项目地址为 [cnlaosiji/OpenWT-GroundCrew](https://github.com/cnlaosiji/OpenWT-GroundCrew)。右上角「地勤站更新」和信息图标都能打开「关于与更新」，复制按钮只复制这一固定地址。

## 使用

- 使用原名 OpenWTLauncher.exe 或 WOPLauncher.exe。Windows x64 自包含版需要 WebView2 运行时。保留上次选择的 OpenWT 或 WOP 目录。游戏差分、本地导入与模组更新入口不变。
- 默认选择稳定版。启动时检查和自动后台下载均默认关闭。自动下载要求已绑定公钥并开启启动检查，只在启动检查发现新版时触发。手动检查只展示版本和说明。下载时可关闭弹窗，右上角保留进度。暂停和网络中断后可在本次会话继续，服务器不支持 Range 时重下。关闭启动器后清除临时下载。
- 未绑定发行公钥时不会访问启动器更新源，检查、自动下载与安装均禁用。给定目录的游戏、补丁与模组功能仍可用。其他独立更新源沿用各自设置。
- 下载完成后点「退出并更新」，核对版本并确认。关闭游戏后操作。启动器退出后，已验证的自身副本在同一固定磁盘替换原文件，运行一次不可见的 WebView2 界面检查。完成后重新打开地勤站，在关于页查看结果。不会自动启动游戏。
- 新版启动或界面检查失败时恢复旧 EXE。每次备份留在原程序旁的 .groundcrew-随机编号/，内有与原程序同名的旧版。进程被强行终止、停电或文件被其他程序锁定时，可能需要手动恢复。先退出启动器并核对备份哈希，再从该目录复制旧版回原位置。不要把名称相似的陌生程序当成备份。
- 原配置保留在 %LOCALAPPDATA%\WOPLauncher\settings.json，更新设置单独使用 groundcrew.json，最近一次替换结果为 groundcrew-result.json。原生 OpenWT 设置和玩家存档不参与替换。

## 信任与构建

在私有源码根目录使用 .NET 10 SDK、Node.js 和 PowerShell 7。默认发布命令生成未绑定版。未绑定版不支持从 UI、环境变量、配置文件、附件或命令行导入公钥。首次启用正式自更新须经可信渠道手动分发已绑定版。

~~~powershell
dotnet publish WopLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/groundcrew-offline
~~~

正式绑定需要两个编译参数。GroundCrewPublicKey 指向只含单个 P-256 PUBLIC KEY 的 SPKI PEM。GroundCrewSpkiSha256 是独立可信渠道确认的 SPKI DER SHA-256 小写十六进制指纹。不要从待验证的发布包中同时取得两者。不要向启动器工程提供私钥。下列命令中的变量必须预先由维护者设置。

~~~powershell
if (!$env:GROUND_PUBLIC_FILE -or $env:GROUND_VERIFIED_PIN -cnotmatch '^[0-9a-f]{64}$') { throw '缺少已独立核验的公钥和指纹' }
$pub = (Resolve-Path -LiteralPath $env:GROUND_PUBLIC_FILE).Path
dotnet publish WopLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -t:Rebuild "-p:GroundCrewPublicKey=$pub" "-p:GroundCrewSpkiSha256=$env:GROUND_VERIFIED_PIN" -o dist/groundcrew-bound
if ($LASTEXITCODE) { throw '构建失败，禁止使用旧目录内的文件' }
~~~

scripts/trust.cjs 在编译前解析公钥、核对曲线和指纹，再写入中间目录的编译单元。缺少任意一项、指纹不匹配或混用测试构建会失败。两项都省略时只生成离线版。正式构建不得设置 GroundCrewLab 或 LabKey。打包附件使用 OpenWTLauncher.exe，保持产品 OpenWT GroundCrew 和三段版本加第四段 0。发布前需单独审核本地素材许可。

## v1 协议

- 稳定入口为 https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/latest/download/latest.json ，测试入口同目录 beta.json，签名使用各自文件名加 .sig。两个通道都依赖 latest 中相应的一对文件。只跟随 HTTPS 默认端口的 GitHub 附件域名跳转。
- 原始 JSON 为无 BOM 的 UTF-8，最大 64 KiB，签名为 ECDSA P-256 SHA-256，IEEE P1363 固定 64 字节的标准 Base64。先验签，再检查唯一字段、schema、产品、通道、版本与附件。测试通道标签为 beta-vX.Y.Z，稳定通道为 vX.Y.Z。两者均只接受高于当前版本的安装。
- 下载上限 256 MiB。检查字节数、SHA-256、PE 版本及产品。备份进程只处理上级目录中与自身同名、同哈希的启动器，使用限当前用户的随机命名管道双向核对进程身份，重新验签及校验附件，等待原进程退出后替换。启动参数无法指定更新路径、公钥或任意命令。
- 模组与核心适配包使用独立的 OpenWT-GroundCrew-Updates 索引。地勤站 0.5.0 的 [更新中心](UpdateCenter.md) 单独管理这些包。

## 离线复验

独立验签器只读取输入并返回 JSON，退出码 0 表示通过，1 表示拒绝。传入公钥只对该次验证有效，不改变启动器信任配置。需要 .NET 10。

~~~powershell
dotnet build tools/Verify/Verify.csproj -c Release
dotnet tools/Verify/bin/Release/net10.0/GroundCrewVerify.dll public.pem latest.json latest.json.sig OpenWTLauncher.exe stable 0.3.0
~~~

在已有构建依赖的开发环境运行下列命令。测试脚本每次创建新目录、独立临时密钥和本地模拟发布源。仅测试构建允许模拟下载和注入健康检查失败。测试程序不用于分发。

~~~powershell
dotnet restore WopLauncher.csproj -r win-x64
dotnet restore tools/Verify/Verify.csproj
./scripts/Test-GroundCrew.ps1 -Output (Join-Path $env:TEMP ('groundcrew-' + (New-Guid)))
~~~

界面图标源为 ui/groundcrew.svg。已包含多尺寸 ICO，仅重制图标时需 Node.js 的 sharp 模块及 node scripts/icon.cjs。
