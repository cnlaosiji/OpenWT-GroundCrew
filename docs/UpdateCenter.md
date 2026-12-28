# OpenWT 地勤站 0.5.0 · 更新中心

独立维护的第三方社区项目。Windows x64 自包含版需要 WebView2 和受信任的 OpenWT 安装所附的 Python、ModSDK 及原生管理器，玩家无需安装 .NET SDK。

## 玩家操作

1. 选择 OpenWT 根目录后打开「更新中心」。先看本地版本、开关与加载状态。可按名称、ID、作者或分类搜索，切换全部、已安装、可更新和需处理。「状态诊断」调用上游 mods.explain 使用的 core.mod_activation.explain，读取原生预览的注册表。已打开开关、被原生清单选中、合成缓存就绪和当前对局实际行为分别判断。无法核验时显示待核对。
2. 已绑定模组目录公钥的版本可选择「检查更新」或「离线目录」。离线目录含 catalog.json、catalog.json.sig 和选中条目对应的原始 ZIP。两种来源使用相同验证流程。默认未绑定版会禁用这两个入口，仍可管理本地模组、查看状态和核对回退记录。单独提供 artifacts.json 不构成可信发布。
3. 「锁定版本」保留当前版本并拦截普通替换、卸载与回退。解除锁定后才可改变版本。「忽略此版」只跳过此目录版本，不影响下一版。偏好按游戏目录保存在 %LOCALAPPDATA%\WOPLauncher\catalog-*.json。原 GitHub 独立源仍从「模组管理」检查，游戏差分、地勤站自身升级、WOP 旧增强补丁均有独立入口。
4. 可单项预览或勾选后批量预览。只下载选中条目的附件。缺少必要依赖时请一起选择或先启用依赖项。目录的 buildId 必须准确匹配，原生 mod.json 的 compatibility 只提供提示。原生管理器负责核对目标、冲突、存档引用及变更令牌。遇到冲突先返回模组页调整。
5. 普通模组安装会按上游规则启用，回退时恢复旧 ZIP 并在原先停用时再请求原生停用。全新安装回退对应原生卸载。支持标准 Mod/ID.zip，目录包及非标准旧文件名需先在模组管理页处理。每个 ID 保留最近一次更新的回退记录，位于游戏根目录 .wop-launcher/catalog/。更新后文件发生变化时停止覆盖。
6. 火控必须通过配套预览安装，单独导入、单包升级和单独卸载均被阻止。日常启停仍走原生管理器。撤销请用「配套回退」。本版内置的受信桥接工具只支持构建 2.63.0.32-9501ac2dfa2269b3 和对应的 wop.fc 1.3.1 双包。遇到同名目录、未知改动或其他模组影响时保留文件并报告。备份在 work/groundcrew-wop.fc/。如上次配套提交中断，先确认原操作已结束，再用右侧「恢复中断事务」，不要删除原生锁。
7. 混合批次分两步，普通模组先提交，火控随后基于最新状态重新预检，再单独确认。第二步取消或失败时第一步仍保留。需要完整撤销时先回退火控，再按依赖顺序回退普通模组。后续其他模组变更可能使火控回执过期。

## 编译期信任

目录源为 https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/latest/download/catalog.json ，签名使用同地址加 .sig。目录只接受原始无 BOM UTF-8 JSON、标准 Base64 的 ECDSA P-256 / SHA-256、IEEE P1363 固定 64 字节签名，公钥为 SPKI PEM。只允许固定仓库和与 ID、版本一致的附件路径。校验单个附件的大小、SHA-256、ZIP 路径、API 2 声明、ID、版本和 dependencies 字符串数组。v1 火控视为 paired，v2 同时支持 native 和 paired。下载包中的安装程序不会被运行。

模组目录与启动器更新使用独立编译参数。交付版两者均未绑定。下面的编译命令只适用于已独立核对公钥指纹的维护者，必须从可信渠道取得 SPKI DER SHA-256 小写指纹。不要采用下载目录自带公钥建立生产信任。生产构建不能传入 CatalogLab、GroundCrewLab 或测试公钥，运行时不能导入公钥。启动器自己的绑定参数见 GroundCrew.md。

~~~powershell
if (!$env:CATALOG_PUBLIC_FILE -or $env:CATALOG_VERIFIED_PIN -cnotmatch '^[0-9a-f]{64}$') { throw '需先核对公钥和指纹' }
$pub=(Resolve-Path -LiteralPath $env:CATALOG_PUBLIC_FILE).Path
dotnet publish WopLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -t:Rebuild "-p:CatalogPublicKey=$pub" "-p:CatalogSpkiSha256=$env:CATALOG_VERIFIED_PIN" -o dist/groundcrew-050
if ($LASTEXITCODE) {throw '停止交付'}
~~~

默认离线版省略两项 Catalog 参数。发布产物使用 OpenWTLauncher.exe 文件名。内嵌脚本来自 scripts/pair/，变更时须重新核对上游目标、包指纹、桥接模板和回退兼容性。仅允许从构建资源还原受信脚本，不从下载目录取用工具。

## 维护者复验

tools/CatalogVerify 使用与启动器相同的签名和附件解析代码。只读命令依次传入联调公钥、离线目录和构建号，成功返回 0，拒绝返回 1。验签器不运行安装，不提供生产密钥配置入口。完整安装另有内嵌桥接和原生预览检查。

~~~powershell
dotnet publish tools/CatalogVerify/CatalogVerify.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/verifier
.\dist\verifier\GroundCrewCatalogVerify.exe test-public.pem assets 2.63.0.32-9501ac2dfa2269b3
~~~

scripts/Test-Catalog.ps1 可对带 v1/assets、v2/assets 和 test-public.pem 的签名样例目录做拒绝场景测试。CatalogLab.cs 只编译在 CatalogLab 测试构建中，要求专用空存档副本、占位 OpenWT.exe 和隔离标记，HTTP 请求只从本地样例返回。禁止分发测试构建。

## 游戏版本补丁

模组管理与更新中心顶部的金色卡片通向同一个独立分区。红色角标显示有可用更新的已安装补丁数量。它不包含普通模组、未安装的补丁、已锁定或忽略的版本以及构建不匹配的条目。未核对目录时不使用旧记录提示更新。

只有地勤站签名目录的 category 精确写作“版本补丁”时才进入分区。普通模组名称或自带标记不会触发分类。社区补丁拥有自己的版本号，不改变 OpenWT 本体版本。请在分区内核对修复说明和适用构建，单独预览、确认、启停或回退。批量操作不能修改这些补丁。上游本体升级仍走“差分更新”。
