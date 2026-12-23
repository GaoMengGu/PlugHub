# PlugHub 插件包编写技能

从 `GaoMengGu/PlugHub` 安装与框架版本对应的技能。原技能仓库的内容已从提交 `1dd3c98` 迁入此目录。今后的契约、示例与技能变更在同一个拉取请求中维护。

| 语言 | 可独立安装的仓库路径 | 使用说明 |
| --- | --- | --- |
| 中文 | [skills/plughub-package-authoring](plughub-package-authoring/SKILL.md) | [中文指南](README.zh-CN.md) |
| English | [skills/plughub-package-authoring-en](plughub-package-authoring-en/SKILL.md) | [English guide](README.en-US.md) |

让客户端读取仓库根目录的 [skills.json](../skills.json)，或按上表导入一个完整目录。升级已有安装时将来源改到本仓库，技能名称保持不变。每个目录自带使用手册、插件契约和验证器。其他客户端的可选模板在 [agent-entries](agent-entries/README.md)，无需覆盖项目自身的指令文件。

两个技能目录各自附带与仓库根目录一致的 [MITNC-1.0 许可](../LICENSE)，独立分发时请保留该文件。

## 维护约定

- 调整清单、发现、安装或自启规则时，一起更新[框架 Schema](../config/schemas/packages.schema.json)、[自启示例](../config/startup-package.example.json)、双语参考文档和回归用例。框架兼容读取旧清单，技能按新包交付要求检查。
- 在中文技能目录的 `tools/PlugHub.PackageValidator/` 维护 `Program.cs` 和 `AssemblyInspection.cs`，版本规则维护在[框架源码](../src/PlugHub.Framework/Packages/PackageVersions.cs)。执行 `pwsh -NoProfile -File scripts/test-skills.ps1 -SyncValidator` 同步两种语言的副本并运行测试。常规检查遇到差异会失败。
- 从仓库根目录执行 `pwsh -NoProfile -File scripts/test-skills.ps1`。使用 PowerShell 7.4 或更新版本、.NET 8 SDK 和运行时。检查涵盖索引、单目录安装、双语示例、框架 Schema 和自启规则。框架测试在独立的验证工作流中一同运行。
- 技能目录用于开发，保持与 Revit 的安装和更新包分离。运行时行为需要在 Windows 和 Revit 2020 中另行验收。
