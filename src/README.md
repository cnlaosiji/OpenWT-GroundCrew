# OpenWT 地勤站 0.6.8

独立维护的社区启动器。支持 OpenWT 和旧版 WOP。运行需要 Windows x64、.NET 10 Desktop Runtime 和 WebView2。选定游戏根目录后才读取本地资源。

## OpenWT 启动状态

启动按钮会显示当前阶段和已等待的秒数。地勤站只读取本次新增的启动日志与临时目录标志，发现所选游戏目录的客户端进程后才显示“游戏运行中”并按设置最小化。更新后首次启动可能较慢。此功能不会预热、修改或清理缓存，也不会跳过原有验证。

## 构建

在包含 src 和 tools 的目录运行 `pwsh -NoProfile -File ./tools/Build-Release.ps1`。建议 .NET SDK 10.0.405、Node.js 22 及 PowerShell 7。可用 -Dotnet 指向指定 SDK 的 dotnet.exe，-Output 指向新的独立输出目录，-Feed 指向本地 NuGet 源。默认输出 delivery/OpenWTLauncher.exe 和 notices，旁边的 .build-delivery 仅供构建核验。NuGet 版本与内容摘要由 packages.lock.json 固定。源码附带编译时公钥，运行时不能替换。官方发行入口的签名不由本脚本生成。

内置补丁客户端为 OpenWTFixes 0.6.7，放在 trusted-fixes/OpenWTFixes.exe。构建和执行前核对 SHA-256。对应的独立源码包为 OpenWTFixes-0.6.7-rc6-source.zip，保留工具的 LICENSE 和 OPENWT-NOTICE.txt。内置数据来自 [公开补丁 0.1.1](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/tag/groundcrew.fixes.v1_0_2-v0.1.1)，三个附件原样放入 trusted-fixes/builtin。

## 启动器网盘入口

打开“地勤站更新 → 关于与更新”，可在“网盘下载”查看夸克网盘。点击后先核对域名，再选择打开或复制链接。清单从项目固定的 GitHub 地址匿名直连获取，用启动器现有公钥验签。链接仅保存在当前面板会话内，面板关闭时失效。版本检查与网盘入口互相独立。网盘仅供手动下载，不用于自动安装，也不标注未经核实的版本。

## 游戏资源

配图来自玩家选定的安装目录，仅在内存中保留当前目录的数据。OpenWT 读取 5 张散图和 5 张归档图片，WOP 还读取 4 张旧载具卡图。只显示与 trust/original-art.sha256.json 一致的图片。不随源码分发游戏配图或 HQ01 完整文件清单。高清页支持只读检查和本地 ZIP 结构预检。没有完整清单时按组件摘要核验，空间按整包估算。旧事务恢复需要已核对的原始清单位于所选根下的 work/groundcrew-hq/hq01.json。

支持先安装火控 1.3.1 再首次隐藏低清提示。回退火控时保留当前提示设置。需要保留火控原始回执和首次提示模组的独立备份。

## 离线安装与后续更新

打开“游戏版本补丁 → 安装内置补丁”预览 0.1.1，确认后才安装。回退会恢复到未装综合补丁的状态。点击“检查更新”才查询 GitHub 正式发行列表。版本相同时不下载附件，有新版则下载清单、签名和数据包，由内置工具验签并核对版本。更新前会再次预览。优先直连 GitHub 的签名静态目录，命中 30 分钟缓存时会显示检查时间，可点“强制刷新”。同一版本已验签的补丁包会在本次会话中复用，切换目录或退出时释放。静态入口暂不可用时会查询正式发行列表，签名或格式错误则停止。可在“下载加速”选择 gh-proxy.org、ghproxy.net 或已保存的自定义站点。第三方可见 IP 和公开文件地址，所选线路仅用于本次补丁下载。加速失败会回到直连。离线附件不联网。

静态目录与内置工具共用编译期目录公钥。默认将最近一次有效的签名目录存于启动器用户数据目录下的 fixes-latest-102.json，每次使用前重新验签。旧版单包模组和 WOP 依赖 GitHub API 的附件摘要，成功读取的发行元数据按仓库在内存中保留 30 分钟，合计最多 24 MiB、256 个仓库。API 限流时间写入 github-api-cooldown.json，共用本地恢复时间。离线安装无需请求 API。

## 拖入本地资源

可在 OpenWT 任意主页面拖入综合补丁整包、离线目录或同时选中清单、签名和 ZIP。单拖数据 ZIP 时会查找同目录的清单和签名。仅当两者都没有且数据包与内置版本完全相同时使用内置三件套。整包中的程序不会执行。

普通模组可批量拖入队列。签名模组目录、作者离线目录、独立升级 ZIP、.openwt、.wop 和各自的索引走对应入口。高清 ZIP 保留只读预检。不同类型请分别拖入。

## 许可

自写代码按 GPL-3.0-only，详见 LICENSE 及 licenses/GroundCrew.txt 中有关 WebView2 的附加许可。保留各第三方组件的原许可证、来源和声明，详见 licenses。
