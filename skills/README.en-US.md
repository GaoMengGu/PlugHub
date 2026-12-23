# PlugHub Package Authoring

The framework and skills are maintained in `GaoMengGu/PlugHub`. Select the revision matching your target PlugHub installation. Both skill directories include their own references and validator.

Check the installed framework first. Build and validate locally before copying a complete package into the confirmed scan directory. The user refreshes manually. Report installation, build, validation, copy and runtime results separately.

Both installable directories include the [MITNC-1.0 license](../LICENSE). Retain it when distributing a standalone copy.

## Installable Paths

| Language | Skill name | Path |
| --- | --- | --- |
| Chinese | `plughub-package-authoring` | `skills/plughub-package-authoring` |
| English | `plughub-package-authoring-en` | `skills/plughub-package-authoring-en` |

When an agent receives this repository URL, it should read [skills.json](../skills.json) first and then use its native skill installer, repository import, or subpath loading mechanism for the listed paths. Do not assume a machine-specific local install directory.

## Agent Entries

Cross-agent entry files are collected under [agent-entries](agent-entries/README.md):

- `agent-entries/core/`: shared identity, SOUL, and AGENTS entries, Chinese by default with English variants.
- `agent-entries/hermes/`: Hermes entry point.
- `agent-entries/openclaw/`: OpenClaw entry point.
- `agent-entries/trae/`: Trae entry point.
- `agent-entries/codebuddy/`: CodeBuddy entry point.

## Scope

The skill is for creating, reviewing, or repairing PlugHub packages. It covers:

- `packages.json` / `*.packages.json` manifests.
- Package-relative `dist/*.dll` payloads.
- `Autodesk.Revit.UI.IExternalCommand` command types.
- Explicit `autoStart` / `startupType` with synchronous `IExternalApplication` startup, event-only packages, and legacy state migration. See the selected skill's package contract and verify matching framework/Contracts before delivery.
- `PlugHub.Contracts` module descriptors.
- Icons, build scripts, package sources, and validation evidence.
- Portable use across Codex, Hermes, OpenClaw, Trae, CodeBuddy, and similar agents.

## Validation

Run from the PlugHub repository root with PowerShell 7.4+ and .NET 8. The first command runs the combined skill checks. The second validates one package. Replace the example directory with your package root.

```powershell
pwsh -NoProfile -File scripts/test-skills.ps1
dotnet run --project skills/plughub-package-authoring-en/tools/PlugHub.PackageValidator/PlugHub.PackageValidator.csproj -- "D:/ExamplePackage" --framework-version V1.5.7
```

Replace the example version with the target PlugHub version. The default check covers manifests, paths and managed DLL metadata. Use `--manifest-only` for early manifest and path checks only. Run full verification before delivery.

Runtime behavior still requires a smoke test in Windows + Revit 2020 with a safe test model. Static validation and compilation do not replace Revit runtime verification.
