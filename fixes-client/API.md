# 补丁客户端 CLI · 0.6.9

适用 OpenWT 1.0.2，构建 2.63.0.32-9501ac2dfa2269b3。使用 Windows 本机绝对路径，启动器通过 ProcessStartInfo.ArgumentList 逐项传参。双击或 ui --root ROOT 为中文交互入口。以下命令不交互。

```text
OpenWTFixes.exe version
OpenWTFixes.exe selftest
OpenWTFixes.exe status --root ROOT
OpenWTFixes.exe prelaunch --root ROOT
OpenWTFixes.exe check --local DIR
OpenWTFixes.exe preview-install --root ROOT --local DIR
OpenWTFixes.exe install --root ROOT --local DIR --token TOKEN --yes
OpenWTFixes.exe preview-uninstall --root ROOT
OpenWTFixes.exe uninstall --root ROOT --token TOKEN --yes
OpenWTFixes.exe recover --root ROOT --yes
```

* stdout 单行 UTF-8 JSON。退出码 0 且 ok=true 才成功。错误返回 1，参数错误返回 2，包含 error、message，launchAllowed=false。非零、超时、缺字段、非预期日志均停止。建议单次等待上限 180 秒。
* version 和 selftest 校验内置资源，返回 toolVersion、buildId、spkiSha256、adapterSha256、runtimeLockSha256、bridgeSha256、targetPolicySha256、schemas、assetsVerified，以及原始 0.1.1 的 catalogSha256 与 packageSha256。
* DIR 下要求原始 fixes-catalog.json、fixes-catalog.json.sig 与 groundcrew.fixes.v1_0_2.zip。启动器获取并核验外层静态 envelope 后，始终使用 --local，重复使用受保护的同一附件目录。独立命令省略 --local 仅检查旧版 0.1.1 固定 GitHub 地址。工具无运行时密钥、主机、脚本或白名单覆盖入口。
* check、preview-install、install 返回已验签候选 id、version、schema、minLauncherVersion、targets、notes、buildId、catalogSha256、sha256、verified。v1 的 minLauncherVersion 为原样空字符串。check 不检查本机，installedVersion 为空。验签和静态检查通过后，仍需游戏根预演才能确认本机状态和实际输出摘要。
* 所有带游戏根目录的成功操作返回 installed、installedVersion、installedSchema、installedTargets、canRollback、launchAllowed。未安装时版本为空字符串、协议为 0、目标为空数组。除带附件命令外，version 是实装版本，未装时回 0.1.1。启动判定只能使用本次 prelaunch。
* 预览返回 changes、token、affectedTargets、addedTargets、removedTargets。数组依次为旧新并集、新增和恢复原件的目标，按 ordinal 排序。changes=false 无需提交。确认前展示版本变化、候选说明、目录和涉及的文件。用户明确同意后以原参数、token 和 --yes 提交，再复核 status 及 prelaunch。拒绝跨版本重放令牌、同版异包、降级与 v2 回到 v1。旧工具生成的未提交预览请重做。
* recovery_required 时阻止启动，明确确认后 recover，再读 status 及 prelaunch。busy、foreign_lock 等待其他操作，stale_preview 重新预览。signature、update_tool、unsupported_version、package、metadata_conflict、backup_conflict、unsafe_path 及目标或依赖冲突均保留现场，禁止自动覆盖或清锁。
* 启动器在所有启动入口先持有 Windows 命名互斥 Local\OpenWT.GroundCrew.Fixes.v1，再调用 prelaunch，要求本次 ok 和 launchAllowed 均为 true，持有至游戏建立活动标记。不得持有该互斥调用 install、uninstall 或 recover。工具不启动游戏。

## v2 限额

原始索引 1–65536 字节，严格 UTF-8，无 BOM，无重复键。签名为 88 字节标准 Base64，解码为 P1363 固定 64 字节。ZIP 不超过 1 MiB，仅允许三个非空根文件 delta.json、fixes.json、FIXES.md，各小于 512 KiB。每目标最多 4096 个按原件偏移严格递增且互不重叠的编辑，单个输出文件不超过 2 MiB。当前 v2 固定同仓库的 groundcrew.fixes.v1_0_2-p2-vX.Y.Z 正式标签，最低补丁版本 0.1.3。

## 固定目标例外

第 32 项 core/session_composer.py 的签名身份永远是 stock，且必须同时声明 core/reactive_gui.py 和 GC102-014。安装器以完整哈希选择已知的原版或火控布局，不从 ZIP 接收变体。合法火控切换不改变已装补丁的目录哈希。预演后切换应重新预演，事务中切换时返回 bridge_changed，未知布局返回 bridge_layout；两者均禁止自动覆盖或自动删锁。
