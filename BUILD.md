# OpenWT 地勤站 0.8.5-beta · 开发与构建

**Windows 构建前请先保护 PATH。** 在首次启动任何 .NET SDK 命令之前，在本次 PowerShell 7 进程内执行以下设置。每次构建复用同一个可写目录。让还原、编译和验证子进程继承这两个值和原有 PATH。若工具重建环境，请在实际执行端重新注入并检查。无需改写用户或系统 PATH，也无需设置全局环境变量。

```powershell
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_CLI_HOME = Join-Path $env:LOCALAPPDATA 'OpenWT-GroundCrew-Build'
```

[返回首页](README.md) · [安装说明](INSTALL.md) · [补丁发行规范](PATCH-RELEASE.md)

使用 -Beta 构建常规测试版。2.3.0 R5 使用独立的验签公钥和固定包摘要。构建不生成 AI 安装包或签名。

## 从源码包构建

保持解压后的文件层级和换行。需要 Windows x64、PowerShell 7、.NET 10 SDK、Node.js 和 Microsoft Edge WebView2 Runtime。首次还原依赖需要可用的 NuGet 源或本机缓存。请在解压后的根目录执行。

```powershell
pwsh -NoProfile -File ./tools/Build-Release.ps1 -Beta
```

0.8.5 的启动阶段和等待计时由 `src/OpenLaunch.cs` 与界面共同显示。免责声明位于启动器设置中。补丁工具为 0.7.2，内置综合补丁仍为 0.1.1。

主项目位于 `src/`，输出为 `beta/OpenWTLauncher.exe`。构建使用公开的信任锚，不需要私钥或游戏目录。签名清单由发行者另行提供。自行修改后的程序不会得到发行者签名。

## 内嵌组件

- `fixes-client/` 含 0.7.2 补丁工具的对应源码、目录验签公钥、许可证及构建材料。运行以下命令可重建工具并离线复核 0.1.1。验证涉及的 SDK 版本为 10.0.405，其他版本的产物摘要可能不同。工具使用游戏目录中经过校验的 Python 环境。随包的 runtime.lock 只记录指纹。
- `src/trusted-fixes/OpenWTFixes.exe` 的 SHA-256 为 `de32da37a9d3c58a38e2edf9305b9d7b9833961ef522f039addc52b7448eb4a1`。自行更改工具后，应同步检查启动器源码与构建脚本中的摘要。旧的独立工具和新版工具版本不同。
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

## 内置火控与公测适配

- `src/trusted-fire/` 的两份 1.3.1 ZIP 只包含 UTF-8 文本。使用 ZIP 工具打开即可取得策略脚本、声明和增量。程序随包提供这些文件，由玩家在下载中心主动启用。独立模组声明中的默认值只描述游戏加载模组时的选项，启动器不会因首次运行就安装它。
- `src/trust/fire.json` 和 `trial.json` 分别对应 1.3.1、2.1.3，保留各自的 `.sig`。程序核验目录签名、版本、目标构建、文件长度和 SHA-256。`src/scripts/ai213/` 包含配套安装服务和脚本增量，信任清单与可执行文件共同固定版本。公测版的两份安装 ZIP 在玩家选择安装后从[松山猫的模组仓库](https://github.com/cnlaosiji/OpenWT-MyMods)单独获取。
- 运行 `python -B ./tools/verify_fire.py` 可在内存中按原有顺序和时间戳复建两份 1.3.1 归档并核对配套服务摘要。归档使用 Deflate 等级 9。不同 zlib 版本可能产生不同的压缩字节。此步骤不运行游戏、不下载公测安装包。
- 改动策略、清单或配套服务后，原始签名和固定摘要不适用于新内容。不要将本地改动冒充正式发布。

[1.3.1 策略和增量构建源码](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/tree/8ce4f77a88de72b1da4b708bcbeaf4bd06864a03/ai) 单独保留在补丁仓库。2.1.3 模组源码随[松山猫的模组仓库](https://github.com/cnlaosiji/OpenWT-MyMods)发布。地勤站自写代码沿用 GPL-3.0-only。OpenWT 接口对应的 MIT 声明见 [OpenWT-MIT.txt](notices/OpenWT-MIT.txt)。

## 扩展版综合补丁

签名目录的两个版本共用正式公钥，使用独立的静态文件和发行标签。随包的 tools/patch_v2.py 只复核已经签署的附件。受控路径表位于 fixes-client/targets.json 和 src/trust/fixes-targets.json。工具上的 targets.lock 另含原件长度。发布前核对两份路径表完全一致，详见 [发行规范](PATCH-RELEASE.md)。

## 更新检查与缓存

综合补丁优先读取静态目录，成功验签后保存在本地，30 分钟内可跨进程重启复用。强制刷新只跳过本地结果，GitHub API 限流冷却仍然有效。旧版仓库的 Releases 元数据只在进程内按仓库复用，最多 30 分钟，容量上限 256 项和 24 MiB。相同请求会合并，失败响应不会进入成功缓存。客户端仍须校验具体清单和下载内容。


请显式使用 -Beta 编译测试版。若使用离线缓存，可通过 -Feed 指向空目录。自行复建只生成测试程序和许可，不能替代 0.7.11 签名备份。
