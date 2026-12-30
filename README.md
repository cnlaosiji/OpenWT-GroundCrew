# OpenWT 地勤站

**OpenWT 地勤站是一款为 OpenWT 玩家制作的社区启动器。** 在首页调好画质、选好模组，就能直接启动游戏。想装新模组或综合补丁，把包拖进窗口就行。

**[下载 Windows 版](https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/download/v0.7.5/OpenWT-GroundCrew-0.7.5-win-x64.zip)**　·　[最新版本](https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/latest)　·　[安装说明](INSTALL.md)　·　[反馈问题](https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new/choose)

**QQ 反馈群：`535533067`**　主要收集地勤站启动器和综合修复补丁的详细反馈与 Bug 报告。反馈时请尽量附上版本号、复现步骤和报错截图。

![地勤站启动首页，左侧切换模组和更新，右侧调整画质并启动游戏](docs/screenshots/home.png)

## 0.7.5 有什么新变化？

启动前的环境检查失败时，地勤站会根据本次检查结果提示可排查的项目。如果游戏只返回笼统的失败信息，提示会说明原因仍待确认。

需要反馈时，点击右上角齿轮，选择「启动器设置 → 启动诊断 → 导出日志」，将最近一次检查或启动的脱敏诊断摘要保存为 TXT。文件保存在本机，不会自动发送。请先查看内容，再决定是否附到[问题反馈](https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new/choose)中。

本次只更新启动器。内置离线基础补丁仍为 0.1.1，综合补丁 0.1.8 可在「更新中心 → 游戏版本补丁」单独检查和安装。

**旧版更新后标题栏没变？** 在「地勤站更新」里查看上次结果。下载完成后依次点「退出并更新」→「确认退出并更新」，等更新结束再手动重开，过早重开可能取消更新。[查看手动升级步骤](INSTALL.md#安装与更新)

## 第一次使用

地勤站由社区独立维护，下载、使用和更新完全免费。适用于 **Windows 64 位和 OpenWT 1.0.2**。请先准备好游戏本体。

1. 下载上面的 Windows 版，完整解压到一个单独的文件夹。
2. 打开 `OpenWTLauncher.exe`，选择你的 OpenWT 游戏目录。
3. 看到右上角显示「已识别」后，点右下角的「启动游戏」。

打不开启动器？请先按[安装说明](INSTALL.md)检查运行环境。

## 开玩前，顺手调好画面

在首页就能切换全屏或窗口模式、调整分辨率和声音。想提高帧率，可以先试试「性能」预设。只想隐藏低清提示，打开「关闭低清提示」即可，原有画质设置会保留。

## 找模组、装模组

在「更新中心」打开「社区精选」，可以按名称、作者或标签找模组。也可以把作者分享的 GitHub 仓库地址粘贴到「作者仓库」，查看这个作者发布的其他模组。

下载后，把模组包或已解压的文件夹拖到地勤站窗口。普通模组会进入「安装队列」，你可以先核对名称、版本和依赖，再决定安装哪些。以后想换一套玩法，可以在「模组管理」里切换预设。

![安装队列支持拖入模组包或文件夹，也可以点添加目录或添加文件](docs/screenshots/queue.png)

## 离线安装综合补丁

打开「更新中心 → 游戏版本补丁」，点「安装内置补丁」，就能离线安装随地勤站提供的综合补丁。已有完整补丁包也可以直接拖入窗口，无需解压。

安装前可以展开查看修复内容，预览后再确认。以后点「检查更新」获取新补丁，想恢复原版时点「预览回退」。安装或回退前请先退出游戏。

![游戏版本补丁页面，显示适用版本、修复内容和安装内置补丁按钮](docs/screenshots/patch.png)

## 想自己做模组？

在「社区精选」里打开「模组创建贴士」，可以阅读离线手册、导出开发套件，跟着示例做出第一份模组发布目录。

[社区精选项目](https://github.com/cnlaosiji/OpenWT-GroundCrew-Community) · [模组与补丁源码](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates) · [启动器开发与构建](BUILD.md) · [补丁发行规范](PATCH-RELEASE.md)

**补丁作者请注意**　`core/mode_gui.py` 是保留目标。火控适配器会核对它的原始文件，在完成共存验证前，请勿发布修改该文件的补丁。

## 许可证

Copyright © 2026 cnlaosiji and contributors. 自写代码与原创图标采用 [GPL-3.0-only](LICENSE)，须保留许可、版权和对应源码。根据 GPL 第 7 条，项目作者特别允许将本项目与 Microsoft WebView2 SDK 和运行时链接，并在遵守其条款时分发组合物。第三方声明和例外见 [notices](notices/)，包括 Microsoft WebView2、.NET、OpenWT MIT 和字体 OFL。该许可不涵盖游戏原始文件或商标。
