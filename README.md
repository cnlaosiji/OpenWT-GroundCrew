# OpenWT 地勤站

**OpenWT 地勤站是一款为 OpenWT 玩家制作的社区启动器。** 在首页调好画质、选好模组，就能直接启动游戏。想装新模组或综合补丁，把包拖进窗口就行。

**[下载 Windows 版](https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/download/v0.7.9/OpenWT-GroundCrew-0.7.9-win-x64.zip)**　·　[最新版本](https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/latest)　·　[安装说明](INSTALL.md)　·　[反馈问题](https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new/choose)

**QQ 反馈群：`535533067`**　主要收集地勤站启动器和综合修复补丁的详细反馈与 Bug 报告。反馈时请尽量附上版本号、复现步骤和报错截图。

![地勤站启动首页，左侧切换模组和更新，右侧调整画质并启动游戏](docs/screenshots/home.png)

## 0.7.9 更新了什么？

检查综合补丁时遇到文件短暂占用，地勤站会稍等片刻，最多自动重试两次。仍未通过时，可以查看文件的相对路径和处理建议。

如果地勤站已识别 OpenWT 1.0.2，尚未安装综合补丁，且只有一个受支持的文件缺失或仍是已核准的 1.0.1 旧文件，其余目标均完整，可在「差分更新」选择原始 1.0.1 → 1.0.2 差分 ZIP。请先核对预览，两次确认后才会修复这一项。[查看适用范围和操作步骤](INSTALL.md#如何修复单个本体文件)

已有的综合补丁和陆战 AI 无需重装。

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
