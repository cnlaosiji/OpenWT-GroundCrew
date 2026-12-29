# OpenWT 1.0.2 综合补丁发行规范

以下旧版规则适用于地勤站 0.6.7、0.6.8 的内置工具及其兼容后续版本。内置基线为 [0.1.1](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/tag/groundcrew.fixes.v1_0_2-v0.1.1)。补丁版本独立于启动器版本和本体版本，旧版独立工具不会因此自动获得新版兼容能力。

## 离线复核基线

从源码包根目录运行以下命令。第一步用 Python 3 标准库按原始顺序、存储方式和时间戳在内存重建 ZIP，逐字节比较固定原件。第二步使用随启动器提供的专用工具验签和验证元数据。两步均无需游戏目录。运行工具前请按 README 核对其来源和摘要。

```powershell
python -B ./tools/verify_builtin.py
if ($LASTEXITCODE) { throw '数据原件与内置 ZIP 不一致' }
& ./src/trusted-fixes/OpenWTFixes.exe check --local (Resolve-Path ./src/trusted-fixes/builtin).Path
if ($LASTEXITCODE) { throw '内置补丁验证失败' }
```

0.1.1 的固定 SHA-256 如下，换行、重新压缩或重新签名都会改变原件。

| 文件 | 字节 | SHA-256 |
| --- | ---: | --- |
| fixes-catalog.json | 1221 | `afb2c06143320cf0a67f63fb1ae316f30ca4acf16859620c655e05f0345fbd6e` |
| fixes-catalog.json.sig | 88 | `ce5e1ca64f3b6519d1c99dfac741b24039dc6b504dbfecca9706af2789ca827c` |
| groundcrew.fixes.v1_0_2.zip | 32132 | `3ceb70ecaf319303d3514634179016777a88ab0d96575a8425bdc2d35167eaf3` |

`fixes-data/` 含已发布的三份原文和差分生成材料。[对应的原版补丁源码](https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/tree/groundcrew.fixes.v1_0_2-v0.1.1/fixes/1.0.2/0.1.1) 可供对照。需要重新计算差分时，复制 `fixes-data/` 到独立工作区，在其 `lab/` 下按 `build.py` 的 files 列表放入合法取得、指纹匹配的原始构建文件，并备好 `lab/gui/scripts/offline/modifications.nut` 和 `lab/gui/scripts/missions/mappreferencesmodal.nut`。在 Windows 运行 `python build.py` 会重写该副本的 delta.json。请勿在正式安装目录操作，勿分发 lab、原始游戏文件或账号信息。生成工具只用于开发，玩家端无需运行。

## 旧协议 v1 后续补丁

1. 固定仓库 `cnlaosiji/OpenWT-GroundCrew-Updates`。在 [公开 Releases 列表](https://api.github.com/repos/cnlaosiji/OpenWT-GroundCrew-Updates/releases?per_page=100&page=1) 提供非草稿、非预发布的正式标签 `groundcrew.fixes.v1_0_2-vX.Y.Z`。三段各 1–5 位 ASCII 数字，除 0 外无前导零，按数字比较。下一版须高于所有已发布版本，不得复用标签或替换同版内容。无需把补丁设为 latest。不得改写启动器 latest.json、downloads/launcher.json 或原有模组 catalog.json 来分发补丁。
2. 使用同一原始 OpenWT 1.0.2 构建 `2.63.0.32-9501ac2dfa2269b3` 生成累积差分。固定完整原件摘要集合，实际写入目标只有 `backend/maps.py` 和 `core/reactive_gui.py`。保持 delta.json 的 before、changes、member、display 结构。每个目标记录原始及结果摘要和最多 4096 项有序不重叠的 edits，偏移范围 0 到 2097152。原件、构建、目标或格式变化须先更新工具与启动器支持。
3. 只制作一份纯数据 ZIP，根目录恰好包含 `delta.json`、`fixes.json`、`FIXES.md`，每项 1 至 524287 字节，使用 UTF-8，无目录、链接、加密、脚本或可执行文件。推荐依上述顺序使用 ZIP_STORED。整包最多 1048576 字节。fixes.json 的身份、版本、构建、分类、累积标记和 includes 顺序须与目录一致。
4. 按内置 fixes-catalog.json 的 v1 结构生成 UTF-8 无 BOM 原始目录，最多 65536 字节，不加未知或重复字段。固定 schema 为 1，product 为 OpenWT-GroundCrew-Fixes，id 为 groundcrew.fixes.v1_0_2，openwtVersion 为 1.0.2，buildId 同上，category 为“版本补丁”，cumulative 为 true。version 与标签一致。includes 保留 GC102-001、GC102-002 和此前修复，共 2 至 256 个不重复的 GC102- 加 3 至 5 位数字。notes 填写适用范围、变化和已知限制，非空且最多 4096 个 UTF-16 单元。
5. 目录的 members 记录三个原文文件的 SHA-256。package 仅含 file、url、size、sha256，摘要均用 64 位小写十六进制，size 为实际字节数。附件 URL 只允许 `https://github.com/cnlaosiji/OpenWT-GroundCrew-Updates/releases/download/groundcrew.fixes.v1_0_2-vX.Y.Z/groundcrew.fixes.v1_0_2.zip`。
6. 授权发行者在独立签名环境中签署原始目录字节，使用 ECDSA P-256、SHA-256 和 IEEE P1363 固定 64 字节签名。标准 Base64 输出恰好 88 个 ASCII 字节，无换行。目录公钥 SPKI 的 SHA-256 为 `718c333a968c67763d0a480ef203045b8ca676d2a374673780dd5a82de5660d0`。保持原信任锚，不从附件加载公钥。源码与工具包不含私钥。
7. 同一正式 Release 必须各有一份上传完成的上述三个附件，文件名与大小写固定。另附对应源码、许可及上游声明。标注适用构建及验证范围。发布前用待发的原始文件离线验签、预览，在隔离副本验证首次安装、从旧版升级、同版、拒绝降级、回退及中断恢复。发布后匿名回读列表、附件来源和摘要，再用同一工具复验。公开可见性不能代替验签。

## 静态目录与回滚

补丁发现入口固定为 [Updates 主分支的 fixes/1.0.2/latest.json](https://raw.githubusercontent.com/cnlaosiji/OpenWT-GroundCrew-Updates/main/fixes/1.0.2/latest.json)。它只描述综合补丁，与启动器稳定版更新清单和网盘入口各自独立。旧工具、内置 0.1.1 原件和此前发布的 ZIP 都不需要更换。

静态文件采用 UTF-8 无 BOM，最多 96 KiB，只有下表三个字段。生成器写入紧凑 JSON 和结尾换行。签名覆盖原目录字节，外层仅用于传输。不要重新序列化已签名的目录。

| 字段 | 含义 |
| --- | --- |
| schema | 整数 1 |
| catalog | 原始 fixes-catalog.json 全部字节的标准 Base64，包含原有换行 |
| signature | 原始 fixes-catalog.json.sig 的 88 个 ASCII 字符，直接复制，不再编码 |

### 离线生成与验收

源码包根目录下使用 Python 3.10 以上、PowerShell 7.5 以上和 .NET 10 x64。以下命令只读已有原件，输出路径须全新，父目录须已存在。核对工具固定公钥和签名，检查目录、ZIP、三个成员、差分目标以及版本关系。它只调用源码包中摘要锁定的补丁工具执行 `check --local`。不联网、不签名、不安装。每一步均应检查退出码。

```powershell
$assets = './src/trusted-fixes/builtin'
python -B ./tools/patch_pointer.py create --assets $assets --version 0.1.1 --bootstrap --out ./baseline.json
if ($LASTEXITCODE) { throw '原件校验失败' }
python -B ./tools/patch_pointer.py verify --pointer ./baseline.json --zip "$assets/groundcrew.fixes.v1_0_2.zip" --version 0.1.1 --bootstrap --restore-to ./restored
if ($LASTEXITCODE) { throw '基线复验失败' }
```

0.1.1 样本共 1757 字节，SHA-256 为 `2a9a0aa5c5173ab1a6a9c3b6bdd4477a66b8660925995d21d783aaeaf5df99a1`。restore-to 会把通过核验的目录、签名和 ZIP 还原到新目录。也可用 `--assets DIR` 代替 `--zip FILE`，同时逐字节比对原始目录和原始签名。

后续版本须保留当前最高发行版的可信静态快照，传给 `--previous`。以下示例假设当前最高版为 0.1.1，下一版 0.1.2 已由授权发行者独立签署。版本号仅演示参数。

```powershell
python -B ./tools/patch_pointer.py create --assets ./signed-next --version 0.1.2 --previous ./baseline.json --out ./next.json
if ($LASTEXITCODE) { throw '新指针校验失败' }
python -B ./tools/patch_pointer.py verify --pointer ./next.json --version 0.1.2 --previous ./baseline.json --assets ./signed-next
if ($LASTEXITCODE) { throw '原始附件比对失败' }
```

- 仅固定 0.1.1 可使用 `--bootstrap`。其他版本必须先对上一版目录验签。要求目标版本等于签名目录版本，按三段数字比较。低于上一版拒绝，同版仅接受完全相同的原目录、签名和包，升版须保留此前修复并使用新包。离线工具无法判断调用者提供的合法历史快照是否为最新，发行者需从受控发行记录核对最高版本及摘要，禁止用过期快照作为基准。
- 新版本按上节先准备固定标签的三件原始附件、对应源码和许可。获得发布授权并验收后，先确认该正式 Release 的附件可匿名下载且摘要一致，再把验收过的 next.json 原样放到 Updates 主分支约定路径。只提交这一份静态文件。匿名回读并和本地成品比对，再执行 verify，记录版本、摘要、提交和上一份指针。不要替换旧标签下的附件。
- 静态文件写坏、传输或路径配置出错时，优先恢复同一最高版本已验证的原始指针，或从同批合法三件套复建。若尚未公开更高版本，可恢复最后有效的已发布快照。已公开的新补丁内容有误时停止推广，发布更高版本的累积修正版，禁止覆盖同版或将指针降级。删除入口也无法撤销已发布的 Release，旧缓存仍可能有效。已安装玩家如需撤销，可预览回退到原件。缓存刷新不会卸载补丁。

## 扩展协议 v2

0.6.9 先检查 Updates 主分支 fixes/1.0.2/latest-v2.json，仅该入口返回 HTTP 404 时才会查询 v1。不可用旧缓存绕过新版验签，其他网络失败或坏内容应停止。v1 的 latest.json 和历史标签须保留。启动器自更新清单和网盘入口不参与补丁切换。

- 外层仍为 schema 1，直接携带原始签名及目录正文的 Base64。内部 fixes-catalog.json 使用 schema 2，保留 v1 身份、固定构建、公钥、摘要与大小限制，增加 minLauncherVersion 和 targets。本版支持的最低启动器字段为 0.6.9。补丁版本至少为 0.1.3，标签固定为 groundcrew.fixes.v1_0_2-p2-vX.Y.Z。三个附件名称不变。
- targets 为 1 至 32 个已审核的目标路径，按 ordinal 严格升序排列。数量不得超过当前受控表。只允许既有原件，不支持新增文件、链接或任意路径。core/session_composer.py 仅可使用构建时固定的 bridge.json 中 stock 原件、结果和两处插入，须同时包含 core/reactive_gui.py 及 GC102-014。paired 和 legacy 仅供工具按本机已校验的配套布局选择，禁止由网络附件指定。bridge.json 不进入数据 ZIP。原件身份由固定版本的 published.json、受控表和磁盘摘要共同验证。游戏资源封包只能作为受控只读依赖。
- delta.json 仅含 schema、before、changes。schema 为整数 2，before 至少含旧九项及全部修改目标。changes 的键排序后须逐项等于 targets。每个变化只包含 before、after、edits。字节偏移按原件升序，不重叠，禁止同起点重复插入。fixes.json 中可选的 schema、targets、minLauncherVersion 必须与目录一致。请先在隔离原件上验证结果摘要。
- 指针生成工具仅处理已签名的原件。输入目录放三件套。用可信最高版本静态快照作为 previous，首次从 v1 切换后保持 v2 历史，不能拿过期快照降低基准。先从同一批附件确认正式标签与摘要，再更新独立 v2 文件，保持旧渠道不变。

~~~powershell
python -B ./tools/patch_v2.py --assets $assets --version $version --previous $previous --out ./latest-v2.json
if ($LASTEXITCODE) { throw '拒绝生成扩展目录' }
python -B ./tools/patch_v2.py --assets $assets --version $version --previous $previous --verify ./latest-v2.json
if ($LASTEXITCODE) { throw '扩展目录验收失败' }
~~~

升级以旧目标与新目标的并集进行核验。退出本次补丁的旧目标恢复原件，保留目标也应从原件重建。同版本不同内容、版本降级或从 v2 退回 v1 的更新均不允许。显式卸载与降级更新独立。

**发布限制**　目标表保留 32 项。0.6.8 与 0.6.9 的火控适配器均在 pins.stock 检查 `core/mode_gui.py` 原始摘要。共存验证完成前，签名目标 targets 和差分中的 before、changes 均不得包含该文件。遇到拒绝请停止发行，退回补丁作者重新核查，不要删除签名字段、替换摘要或绕过校验。须先独立验证无火控、已装火控、恢复及回退场景，再由维护者另行审核解除限制。

## v1 安装端约定

进入补丁页只读本机状态。首次安装使用内置三件套。手动检查优先使用签名静态目录，验签成功的补丁目录在本机缓存 30 分钟，跨重启有效，读取缓存时重新验签。强制刷新跳过成功缓存，仍遵守 GitHub API 冷却。静态入口缺失或网络暂不可用时才尝试公开 Releases 列表，核对正式标签和固定附件。签名失败或格式错误直接停止。静态目录与当前版本相同时不下载 ZIP，更新时只请求签名目录中固定的 ZIP。下载和离线输入都交给摘要锁定的内置工具，不执行下载的程序。

- `check --local DIR` 无需游戏根目录。要求成功、verified 为 true，核对 id、buildId、sha256 和签名目录的 version 与标签。此时 installedVersion 为空，不能据此判断是否安装。
- `preview-install --root ROOT --local DIR` 使用同一批文件。需要安装时先展示预览，确认后才允许 `install --root ROOT --local DIR --token TOKEN --yes`。这两个响应的 version 为候选，installedVersion 为实际安装状态。安装后回读 status。其他状态操作以实装版本为准，未安装时 installedVersion 为空，兼容字段 version 回到 0.1.1。
- 已安装相同版本、相同包时无需重复写入。同版异包、降级、原件漂移、备份异常或签名失败均应停止。升级使用已验证的原件备份，禁止叠加差分。回退恢复原件，中断须通过独立恢复流程处理。
