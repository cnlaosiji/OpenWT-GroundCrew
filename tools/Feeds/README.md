# 地勤站静态文件维护

只在主仓库 `cnlaosiji/OpenWT-GroundCrew` 的 `main/downloads/` 发布完成验签的文件。读取端走 raw.githubusercontent.com，不用 GitHub API。资源、公告、测试更新互相独立。下列操作仅供维护者在授权发布时手动进行，工具不含签名、上传或安装功能。

| 文件 | 用途 | 文件不存在时 |
|---|---|---|
| openwt-resources.json | OpenWT 资源目录，签名类型 openwt-resources | 使用程序内置的同类型已签目录，仍要验签 |
| launcher.json | 地勤站自身的网盘入口，类型 launcher-mirror | 按原有启动器逻辑处理，不作为游戏资源 |
| announcement.json | 最新一条公告，类型 announcement | 无公告，不影响启动 |
| beta.json、beta.json.sig | 测试版更新，清单为原始 JSON，签名独立 | 仅清单返回 404 时显示暂无测试版 |

## 准备工具

在仓库根目录用 .NET 10 SDK 构建。以下命令假定使用 PowerShell，工作目录须是仓库外一个新的本地目录。将下例中的路径换成你的实际路径。使用与地勤站相同的发布验签公钥，不读取外置密钥。输出均拒绝覆盖已有文件。

~~~powershell
dotnet build tools/Feeds/Feeds.csproj -c Release
$tool = (Resolve-Path tools/Feeds/bin/Release/net10.0/Feeds.dll).Path
$repo = (Get-Location).Path
$work = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
Set-Location $work
~~~

资源和公告外层都只有 `payload`、`signature`，分别为原始正文和签名的标准 Base64 字符串。签名算法为 ECDSA P-256、SHA-256、IEEE P1363，签名是固定 64 字节。交给现有外部签名流程的是工具生成的**原文件字节**，不带 BOM，不要更改转义、空白或换行。外部流程返回 88 字节标准 Base64 文本，无换行。不要对 Base64 文本再次编码，也不要签外层信封。私钥和未发布材料不入仓。

## 发布一条公告

先读取主分支上次发布的公告。若曾经下架公告，用维护记录中编号最高的已签版本作为基线。只有从未发布过公告时才使用 `first`。示例以首次发布为例。输入文本按 UTF-8 无 BOM 保存。

~~~powershell
$previous = 'first'
# 后续发布改用 $previous = Join-Path $repo 'downloads/announcement.json'
dotnet $tool notice $previous 1 '下载中心使用提示' "$repo/tools/Feeds/examples/body.txt" announcement.payload
~~~

检查正文后在外部签名。随后执行以下命令，验证上次签名和新签名，确认新编号更大。

~~~powershell
dotnet $tool wrap $previous announcement.payload announcement.payload.sig announcement.json
dotnet $tool verify $previous announcement.json
~~~

任一步非零退出即停止。复查主分支没有更新的编号，再单独提交 `downloads/announcement.json`。每次发布只保留最新一条。需要更正时发更大编号，切勿复用旧编号。已读记录由客户端维护，删除远端公告不会清除已读值。多名维护者并行时需在合并前再次核对主分支。

正文示例见 [样例文件](examples/announcement.payload.example)。严格字段为 schema=1、product=OpenWT-GroundCrew、kind=announcement、id、title、body。id 是 1 到 9007199254740991 的整数。标题最多 80、正文最多 2000 个 UTF-16 单元，均不得全空。标题一行，正文可用 LF 换行。不要使用控制字符、格式控制符、尖括号、HTML 或富文本。公告没有跳转和命令字段。客户端只按纯文本显示。信封不超过 32768 字节。

## 更新资源目录

仅接受 `https://pan.quark.cn/s/分享标识?pwd=提取码`，分享标识仅限 ASCII 字母数字，提取码为四个 ASCII 字母数字。先在浏览器人工核对目标确为可公开的 OpenWT 资源目录。以下 URL 为占位示例。

~~~powershell
dotnet $tool resource 'https://pan.quark.cn/s/example123?pwd=A2b3' resources.payload
# 在外部签署 resources.payload，返回 resources.payload.sig
dotnet $tool wrap-resource resources.payload resources.payload.sig openwt-resources.json
dotnet $tool verify-resource openwt-resources.json
~~~

只提交已验证的 `downloads/openwt-resources.json`，同步维护下载说明。不要改写 `downloads/launcher.json`。下次构建若需更新内置回退，把已签文件的完整字节转标准 Base64 后替换 CrewFeeds.cs 的 Fallback，再做断网验签测试。旧客户端离线时仍使用其构建时的已签目录。

## 发布测试版

1. 从新的构建目录运行 `tools/Build-Release.ps1 -Beta`。确认 `GROUND_BETA` 生效，产品为 OpenWT GroundCrew，产品版本 X.Y.Z-beta，文件版本 X.Y.Z.0。版本每段 0 至 65534，三段数字无多余前导零，清单版本不附加后缀。不得用稳定版 EXE 冒充测试版。
2. 在工作目录生成独立的测试清单。以下版本号仅作格式示例。准备对应的 UTF-8 更新说明。

~~~powershell
$exe = Join-Path $repo 'beta/OpenWTLauncher.exe'
dotnet $tool beta 0.7.10 $exe "$repo/tools/Feeds/examples/beta-notes.txt" beta.json
# 使用已有外部签名流程签 beta.json 的原字节，返回 beta.json.sig
dotnet $tool verify-beta beta.json beta.json.sig $exe
~~~

3. beta.json 沿用 CrewRelease schema 1，product 为 OpenWT-GroundCrew，channel 为 beta，另有 version、url、size、sha256、notes。大小上限 65536 字节，EXE 不超过 256 MiB，说明不超过 16000 个 UTF-16 单元。此清单不包进资源或公告信封。
4. 先创建主仓 **Pre-release**，标签 `beta-vX.Y.Z`，附件 `OpenWTLauncher.exe`，配套源码和许可随同该次发行。不要设为 Latest。确认 `https://github.com/cnlaosiji/OpenWT-GroundCrew/releases/download/beta-vX.Y.Z/OpenWTLauncher.exe` 的公开回读与验签件一致。保持稳定 Latest、latest.json 和 latest.json.sig 不变。
5. 将 `downloads/beta.json`、`downloads/beta.json.sig` 在同一次提交中更新，匿名回读两文件和 EXE 后复跑 verify-beta。遇到缓存错位时等待并重查，不能绕过验签。无测试版时两文件一起撤下。签名缺失、错误或超时不是“暂无测试版”。自动下载仅适用于稳定通道，测试版由用户主动选择和确认。已安装测试版的用户手动回到稳定版或按可用的已验证备份回退，移除入口不会卸载客户端。
