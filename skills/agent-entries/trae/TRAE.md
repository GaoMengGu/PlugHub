# Trae Entry Point

Use root `skills.json` to discover installable paths, then load one skill directory:

- `skills/plughub-package-authoring` for Chinese workflows.
- `skills/plughub-package-authoring-en` for English workflows.

In the IDE agent flow, pin the selected `SKILL.md` as the task instruction file and open `references/plughub-package-contract.md` before editing manifests, startup entry points, or legacy state references; read `references/authoring-playbook.md` before rebuilding against new Contracts.

Run package validation with the bundled C# project:

```powershell
dotnet run --project <skill-dir>\tools\PlugHub.PackageValidator\PlugHub.PackageValidator.csproj -- <package-root>
```

Local delivery follows the selected SKILL and authoring-playbook: check/install PlugHub, compile and validate locally, then copy the complete package to the verified scanned directory; the user refreshes manually. Protect existing work, other packages, and config. Report installation/build/validation/copy/runtime states separately; clarify headless blockers through platform comments or panels, not terminal prompts.
