# PlugHub 插件包编写

框架与技能在 `GaoMengGu/PlugHub` 同仓维护。选择与目标安装匹配的版本，按语言导入一个完整目录。每个目录都包含参考资料和校验工具。

先核对目标机上的 PlugHub，再本地编译、验证并将完整插件包复制到确认的扫描目录。用户手动刷新。安装、构建、验证、复制和 Revit 运行结果分开记录。

两个技能目录均包含 [MITNC-1.0 许可](../LICENSE)，独立分发时请保留该文件。

## 可安装路径

| 语言 | Skill 名称 | 路径 |
| --- | --- | --- |
| 中文 | `plughub-package-authoring` | `skills/plughub-package-authoring` |
| English | `plughub-package-authoring-en` | `skills/plughub-package-authoring-en` |

Agent 拿到仓库地址后，应优先读取 [skills.json](../skills.json)，再用自身支持的 skill 安装、导入或仓库子路径加载机制安装以上路径。不要假设用户机器上的本地安装目录。

## Agent 入口

跨 agent 入口文件集中在 [agent-entries](agent-entries/README.md)：

- `agent-entries/core/`：通用身份、SOUL 和 AGENTS，默认中文并提供英文版。
- `agent-entries/hermes/`：Hermes 专用入口。
- `agent-entries/openclaw/`：OpenClaw 专用入口。
- `agent-entries/trae/`：Trae 专用入口。
- `agent-entries/codebuddy/`：CodeBuddy 专用入口。

## 使用边界

该技能用于创建、审查或修复 PlugHub 插件包，重点覆盖：

- `packages.json` / `*.packages.json` 清单。
- `dist/*.dll` 包内相对载荷。
- `Autodesk.Revit.UI.IExternalCommand` 命令类型。
- 显式 `autoStart` / `startupType` 的 `IExternalApplication` 同步自启、纯事件包及旧状态契约迁移；规则见所选 skill 的包契约，投放前核实匹配框架/Contracts。
- `PlugHub.Contracts` 模块描述。
- 图标、构建脚本、包源配置和验证证据。
- Codex、Hermes、OpenClaw、Trae、CodeBuddy 等 agent 的通用使用方式。

## 验证

从 PlugHub 仓库根目录运行，使用 PowerShell 7.4 以上版本和 .NET 8。第一条命令检查技能和框架契约，第二条验证插件包，请将示例路径换成实际包目录。

```powershell
pwsh -NoProfile -File scripts/test-skills.ps1
dotnet run --project skills/plughub-package-authoring/tools/PlugHub.PackageValidator/PlugHub.PackageValidator.csproj -- "D:/ExamplePackage" --framework-version V1.5.7
```

将示例版本替换为目标 PlugHub 版本。默认检查清单、路径和托管 DLL 元数据。`--manifest-only` 仅适合开发阶段检查清单与路径，不能作为完整交付验证。

运行时行为仍需要在 Windows + Revit 2020 中用安全测试模型做 smoke test；静态验证和编译通过不能替代 Revit 运行验证。
