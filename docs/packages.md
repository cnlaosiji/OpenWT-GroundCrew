# 更新包约定

## 第三方模组

保留游戏既有 mod.json 字段。作者可添加 author 与 github，封面使用顶层 preview.png。示例仅展示元数据，实际包还需要游戏内容。

```json
{
  "apiVersion": 1,
  "id": "my_mod",
  "name": "我的模组",
  "version": "1.0.0",
  "author": "作者昵称",
  "github": "https://github.com/owner/my_mod"
}
```

一个公开仓库维护一个模组。发布正式 Release，标签取 v 加三段版本号，附件名取 id 加 .zip。例子为 v1.0.0 与 my_mod.zip。ZIP 顶层放 mod.json，展开总量不超过 128 MiB。可选 PNG 封面建议小于 3 MiB。更新时保持 id 和仓库不变。不要使用内置模组的保留 ID。省略 github 时可以本地安装。

## 增强补丁

按底版制作两个独立的 ZIP。附件名分别为 patch_from_095.zip 和 patch_from_095plus.zip。公开更新源的最新正式 Release 使用 v1.0.0 这样的标签，各附件中的 version 必须相同。本地导入也支持相同结构。

以下 PowerShell 7 示例从两个独立目录生成差异文件包。只处理显式列出的文件。列表为演示用途。请按自己的开发记录选择受管文件。脚本不上传内容。

```powershell
.\scripts\New-Patch.ps1 -BaseVersion '0.9.5+' -Baseline D:\base -Updated D:\changed -Files @('backend/sample.py','data/example.json') -Version 1.0.0 -OutputDirectory D:\packages
```

顶层 patch.json 包含 baseVersion、engine、version、可选 from、notes 与 files。files 的每个元素含 path、before、after。使用正斜杠相对路径和小写 SHA-256。before 为 null 时只允许新建文件。文件内容保存在 files/ 下同名路径，采用完整替换文件。仅安装列出的条目，不执行安装脚本。from 指定已登记的前置补丁版本。省略时仍检查每项文件原始摘要，不会忽略本地差异。

允许的目标为 backend 下的 Python 文件、data 下的 JSON 文件以及 Patch.cs 列出的四个客户端文件。不能通过本协议替换任意其他游戏文件或整个基础安装。游戏 Save、Mod 和个人配置不属于增强补丁目标。配套的原作者升级包需要独立评估适配范围。

## 下载与信任

下载使用公开 GitHub Releases API。程序核对附件名、版本、下载字节数及 GitHub 的 SHA-256 摘要，缺少摘要则停止。GitHub 的校验值不提供独立的作者签名认证。只使用可信来源，尤其是可替换游戏程序的增强补丁。限流或断网时可以使用本地 ZIP。当前不支持私有仓库令牌、断点续传和后台静默安装。
