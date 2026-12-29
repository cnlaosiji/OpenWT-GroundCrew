# OpenWT 地勤站 0.6.7

独立维护的第三方社区项目，面向 Windows x64。游戏、个人原图、账号与存档不在本仓库中。玩家请阅读 [安装说明](INSTALL.md)。[问题反馈](https://github.com/cnlaosiji/OpenWT-GroundCrew/issues/new/choose) · [模组与补丁源码](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates) · [社区精选](https://github.com/cnlaosiji/OpenWT-GroundCrew-Community)

## 从源码包构建

保持解压后的文件层级和换行。需要 Windows x64、PowerShell 7、.NET 10 SDK、Node.js 和 Microsoft Edge WebView2 Runtime。首次还原依赖需要可用的 NuGet 源或本机缓存。请在解压后的根目录执行。

```powershell
pwsh -NoProfile -File ./tools/Build-Release.ps1
```

主项目位于 `src/`，输出为 `delivery/OpenWTLauncher.exe`。构建使用公开的信任锚，不需要私钥或游戏目录。签名清单由发行者另行提供。自行修改后的程序不会得到发行者签名。

## 内嵌组件

- `fixes-client/` 含 0.6.7 补丁工具的对应源码、目录验签公钥、许可证及构建材料。运行以下命令可重建工具并离线复核 0.1.1。验证涉及的 SDK 版本为 10.0.405，其他版本的产物摘要可能不同。工具使用游戏目录中经过校验的 Python 环境。随包的 runtime.lock 只记录指纹。
- `src/trusted-fixes/OpenWTFixes.exe` 的 SHA-256 为 `bcd38271b6259b2c0ee1f12a10259d64c6511ddfc7eb8e9b2f0c55a78600af8a`。自行更改工具后，应同步检查启动器源码与构建脚本中的摘要。旧的独立工具和新版工具版本不同。
- `src/trusted-fixes/builtin/` 保留[公开 0.1.1](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/tag/groundcrew.fixes.v1_0_2-v0.1.1) 的三件原始附件。`fixes-data/` 提供三份可编辑原文、生成差分的 build.py、ground-rules.json、许可及上游声明。重新生成差分需要自备合法的原始 1.0.2 文件，详见[补丁发行规范](PATCH-RELEASE.md)。构建启动器不需要重新生成差分。
- `downloads/launcher.json` 保留独立签名的网盘入口，更换启动器版本无需重写它。
- `tools/patch_pointer.py` 用已有签名和原始数据包生成或复核独立的补丁静态目录。工具只在本地运行，依赖 Python 3.10 以上、PowerShell 7.5 以上及 .NET 10 x64。详见[更新入口与回滚](PATCH-RELEASE.md#静态目录与回滚)。启动器无需安装这套发布工具。

```powershell
pwsh -NoProfile -File ./fixes-client/build.ps1 -AttachmentsDir ./src/trusted-fixes/builtin
if ($LASTEXITCODE) { throw '补丁工具构建或验包失败' }
if ((Get-FileHash ./fixes-client/out/OpenWTFixes.exe).Hash -ne (Get-FileHash ./src/trusted-fixes/OpenWTFixes.exe).Hash) { throw '补丁工具摘要不符' }
```

- `src/CreatorKit.zip` 内含作者工具、测试、文档和示例声明。原生示例不含游戏资源。发布工具与玩家的安装授权相互独立。

- 原图解码依赖 [ZstdSharp.Port 0.8.7](https://www.nuget.org/packages/ZstdSharp.Port/0.8.7)，其 [源码版本](https://github.com/oleg-st/ZstdSharp/tree/0ee6121aaa173b42e68d3c6c8816a68e910e0557) 和 Zstandard 1.5.7 的许可见 [notices](notices/)。还原时使用固定版本的官方 NuGet 包，未将本机依赖缓存打包。

## 更新检查与缓存

综合补丁优先读取静态目录，成功验签后保存在本地，30 分钟内可跨进程重启复用。强制刷新只跳过本地结果，GitHub API 限流冷却仍然有效。旧版仓库的 Releases 元数据只在进程内按仓库复用，最多 30 分钟，容量上限 256 项和 24 MiB。相同请求会合并，失败响应不会进入成功缓存。客户端仍须校验具体清单和下载内容。

## 许可证

Copyright © 2026 cnlaosiji and contributors. 自写代码与原创图标采用 [GPL-3.0-only](LICENSE)，须保留许可、版权和对应源码。根据 GPL 第 7 条，项目作者特别允许将本项目与 Microsoft WebView2 SDK 和运行时链接，并在遵守其条款时分发组合物。第三方声明和例外见 [notices](notices/)，包括 Microsoft WebView2、.NET、OpenWT MIT 和字体 OFL。该许可不涵盖游戏原始文件或商标。
