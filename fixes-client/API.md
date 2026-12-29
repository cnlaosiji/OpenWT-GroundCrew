# 地勤站补丁工具 0.6.7 · Windows x64 · CLI v1

交付 `delivery/OpenWTFixes.exe`，依赖 .NET 10 x64 运行时。独立目录运行，不替换任何启动器或本体文件。仅支持 OpenWT 1.0.2 构建 2.63.0.32-9501ac2dfa2269b3。双击进入中文控制台，也可传入 `ui --root "游戏根目录"`。下列 CLI 命令均非交互，路径请传绝对路径，用 ProcessStartInfo.ArgumentList 分项传参，禁止 Shell 拼接。

```text
OpenWTFixes.exe version
OpenWTFixes.exe selftest
OpenWTFixes.exe status --root ROOT
OpenWTFixes.exe prelaunch --root ROOT
OpenWTFixes.exe check [--local DIR]
OpenWTFixes.exe preview-install --root ROOT [--local DIR]
OpenWTFixes.exe install --root ROOT [--local DIR] --token TOKEN --yes
OpenWTFixes.exe preview-uninstall --root ROOT
OpenWTFixes.exe uninstall --root ROOT --token TOKEN --yes
OpenWTFixes.exe recover --root ROOT --yes
```

* stdout 为单行 UTF-8 JSON，退出码 0 且 ok=true 才成功，1 为拒绝或失败，2 为参数错误。失败含 error、message 和 launchAllowed=false。version 和 selftest 均检查内嵌脚本、运行时清单、公钥与两份许可文件，返回 toolVersion、buildId、spkiSha256、adapterSha256 和 assetsVerified。外部三件附件另用 check --local DIR 校验。status/prelaunch 与两种预览、提交、恢复成功返回 id、version、installed、canRollback、launchAllowed。installedVersion 为已装补丁版本，未安装为空。未提供本地状态的独立 check 返回空字符串。预览返回 changes 和 token。check 独立验签校验数据包，无需游戏目录，返回 id、version、buildId、notes、sha256、verified=true。安装预览和提交也附这些字段。
* 省略 --local 时从 GitHub 的 cnlaosiji/OpenWT-GroundCrew-Updates 固定发行标签 groundcrew.fixes.v1_0_2-v0.1.1 读取。DIR 为同放 fixes-catalog.json、fixes-catalog.json.sig 和 groundcrew.fixes.v1_0_2.zip 的目录。每次都重验，不信任缓存。没有公钥、地址、Python 或脚本覆盖选项。新版检查由启动器选择签名附件，传 --local。
* 先读 status，安装调用 preview-install，展示根路径、notes、版本与改动。changes=false 时结束。仅用户明确同意后以相同参数加原 token 和 --yes 提交，随后读 status。回退用 preview-uninstall 和 uninstall，无需附件。仅 recovery_required 时征得确认后 recover，复查 status 和 prelaunch。busy/foreign_lock 等待其他操作，stale_preview 重新预览，其他错误保留现场。禁止自动提交、强制覆盖、自动恢复或清锁。
* 启动器对所有启动入口先持有 Windows 命名互斥 `Local\OpenWT.GroundCrew.Fixes.v1`，再执行 prelaunch（该子命令不申请此外层互斥），仅本次退出 0 且 ok 和 launchAllowed 均为 true 才允许启动，持有至游戏已建立活动标记。启动器不得持该互斥调用提交或恢复，工具会自行申请。超时、崩溃、缺失、无效输出均停止，建议每次等待最多 180 秒。工具本身永不启动游戏。

# RC6 内置补丁工具接口

交付 delivery/OpenWTFixes.exe，.NET 10 x64 框架依赖，工具版号 0.6.7，内置补丁基线 0.1.1。正式 SPKI、补丁 id、构建、文件名、CLI 参数、退出码和启动器互斥维持原约定。交付摘要以 READY.txt 为准。所有线上与内置安装都由调用方使用 --local DIR，工具不查 Releases。

* check --local DIR 无根目录，返回 verified=true、version（候选）、sha256、notes、buildId、id，installedVersion 为空。调用方比对候选版本和 tag。不可用 check 判断本地状态。
* preview-install --root ROOT --local DIR 和 install --root ROOT --local DIR --token TOKEN --yes 均返回已验签候选 version。installedVersion 是操作后的实际版本（预览不写入）。同版同包 changes=false，降级拒绝 downgrade，同版不同内容拒绝 version_conflict。升级必须用原版备份计算，不叠加差分。
* status、prelaunch、preview-uninstall、uninstall、recover 的 version 是返回时的实装版本，未安装时回 0.1.1，installedVersion 为实装版本或空。0.1.1 旧回执、备份和中断标记继续可用。回退恢复到未装补丁的原版。失败 ok=false、launchAllowed=false。未知版本元数据损坏时保留现场。
* 版本为无前导零的 x.y.z，每段 1–5 位，最低 0.1.1。索引不超过 65536 字节，签名 88 字节无换行，数据 ZIP 不超过 1 MiB。v1 固定三个根成员单件小于 512 KiB。0.1.1 固定原始索引及原始包摘要，新版本仅限相同正式目录公钥签署的累积包，同一构建，同两个目标路径。

