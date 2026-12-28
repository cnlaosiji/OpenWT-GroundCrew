# OpenWT 地勤站 · OpenWT GroundCrew

面向 Windows x64 的第三方社区启动器。支持 OpenWT 及旧版 WOP 的本地游戏目录。本项目独立维护，与 OpenWT 原作者无隶属关系，不包含游戏客户端、账号或存档。

[报告问题](https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new/choose) · [模组与补丁源码](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates) · [版本发布页](https://github.com/cnlaosiji/OpenWT-GroundCrew/releases)

## 0.5.0 候选版

- 管理本地模组、安装队列、设置、依赖和启用状态。通过原生接口预览改动。
- “游戏版本补丁”有独立入口。只从受信目录读取标记，按构建匹配，提供修复说明、预览和回退，不随普通模组批量启停。
- [更新中心](docs/UpdateCenter.md)支持普通包及火控双包。签名目录和[启动器自更新](docs/GroundCrew.md)使用独立的信任配置，未绑定公钥的构建默认锁定对应通道。
- [OpenWT 兼容说明](docs/OpenWT.md)介绍本体升级。请只选择可信安装目录，程序会调用其中的工具。
- “反馈问题”先预览信息，再由玩家打开 GitHub 表单提交。请勿上传账号、密钥、完整日志或个人存档。

源码提交不代表已发布可下载的程序。请以版本发布页的附件为准。部分功能采用隔离副本和本地模拟目录验证，不能保证所有上游构建、第三方模组组合或在线环境均可用。

## 从源码构建

安装 .NET 10 SDK、Node.js 和 WebView2 Runtime。从仓库根目录运行以下命令。界面使用仓库内的原创 SVG 和字体子集，不需要游戏图片或私钥。

~~~powershell
dotnet publish WopLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/client
Copy-Item dist/client/WOPLauncher.exe dist/OpenWTLauncher.exe
~~~

启动器与原版入口并存。使用时保留 OpenWT.exe 和原版启动器。源码中的测试入口和测试公钥仅供隔离验证。

## 许可证

Copyright © 2026 cnlaosiji and contributors. 自写代码与原创图标按 [GPL-3.0-only](LICENSE) 发布。分发本项目或其衍生版本须遵守该许可，向接收者提供相应源码并保留许可与版权声明。

根据 GPL 第 7 条，项目作者特别允许将本项目与 Microsoft WebView2 SDK 和运行时链接，并在遵守其条款时分发组合物。此许可不免除地勤站及其衍生代码的 GPL 源码义务。参见 [WebView2 条款](licenses/WebView2-LICENSE.txt) 和 [声明](licenses/WebView2-NOTICE.txt)。Noto Sans SC 字体子集保留 [SIL OFL](ui/fonts/OFL.txt)，上游 OpenWT 部分保留 [MIT 声明](licenses/OpenWT-MIT.txt)。不主张对游戏、商标或独立第三方模组的权利。
