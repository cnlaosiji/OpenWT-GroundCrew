# 地勤站内置综合补丁工具 RC6

工具版本 0.6.7。基线补丁 0.1.1。Windows x64、.NET 10 SDK，验证使用 10.0.405。最终单文件程序依赖 Microsoft.NETCore.App 10 x64。源码按 GPL-3.0-only 提供，另保留上游声明 OPENWT-NOTICE.txt。没有游戏文件、私人素材、签名私钥或测试密钥。

## 复建

保持源码原始换行。在当前目录用 PowerShell 7 执行，输出位于 out。

```powershell
pwsh -NoProfile -File ./build.ps1
```

可选 -Dotnet 指定 SDK 主程序，-AttachmentsDir 指向已签名三件套。命令执行资源自检，并在提供三件套时验签，不需要启动游戏。也可以直接使用以下命令。

```powershell
dotnet publish ./OpenWTFixes.csproj -c Release -r win-x64 --self-contained false -o ./out
./out/OpenWTFixes.exe selftest
```

## 文件与边界

* Program.cs 处理交互与 CLI，协议详见 API.md。工具不会枚举 Releases。启动器内置首发附件或手动检查新版本后以 --local 调用，检查、预览、确认各自重验。
* FixesContract.cs 和 Attachments.cs 按固定正式 catalog.pem 的 SPKI 校验 P-256/SHA-256 P1363 签名、原始索引、ZIP、成员和目标。0.1.1 固定索引和整包摘要。后续累积包要求 schema 1、原项目和构建、规范版本、对应版本的同仓库 URL、三份数据文件、原件指纹及相同两个修改目标。包内脚本不会被导入或执行。清单与 fixes.json 的 includes 必须一致且含原两个编号。
* Adapter.cs 核验游戏原始清单，使用 runtime.lock 固定的 Python 3.14 运行时与标准库。可信脚本的 SHA-256 固定在 Attachments.cs。只将经验证的附件和历史签名材料写进一次性上下文，并将其摘要传给隔离进程。未签名路径、下载工具和外部 Python 不参与。
* trusted.py 在游戏互斥下复核上下文、精确回执和实际文件。对于 0.1.1，原有回执与锁字节不变。新版安装在 work/groundcrew.fixes.v1_0_2 下保留以索引摘要命名的 .bundle，内容是原始索引、签名和 ZIP 三份数据。状态检查及恢复时由 C# 重新核验。安装回执关联根目录、版本、索引和包摘要。升级从原始 .bak 计算目标，保留原件和升级前版本。逐件替换后提交回执，最后解除事务标记。中断时 recover 还原到操作前状态，卸载回到原版。请保留历史备份和签名材料。
* 项目显式列出编译源和嵌入资源。源码压缩包仅包含重建生产程序所需的源文件、构建脚本、文档、公开信任材料、许可文件和 SOURCE.sha256。
