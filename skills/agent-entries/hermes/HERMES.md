# Hermes Entry Point

Default Chinese entry files:

1. `skills/agent-entries/core/IDENTITY.md`
2. `skills/agent-entries/core/SOUL.md`
3. `skills/agent-entries/core/AGENTS.md`

English entry files:

1. `skills/agent-entries/core/IDENTITY.en-US.md`
2. `skills/agent-entries/core/SOUL.en-US.md`
3. `skills/agent-entries/core/AGENTS.en-US.md`

Use root `skills.json` to discover installable paths, then load one skill directory:

- `skills/plughub-package-authoring` for Chinese workflows.
- `skills/plughub-package-authoring-en` for English workflows.

Read `SKILL.md` first. Load `references/plughub-package-contract.md` before changing manifests, startup entry points, or legacy state references; `references/authoring-playbook.md` before creating a package or rebuilding against new Contracts; and `references/agent-compatibility.md` when adapting commands to Hermes tools.

Run package validation with the bundled C# project:

```powershell
dotnet run --project <skill-dir>\tools\PlugHub.PackageValidator\PlugHub.PackageValidator.csproj -- <package-root>
```

Local delivery follows the selected SKILL and authoring-playbook: check/install PlugHub, compile and validate locally, then copy the complete package to the verified scanned directory; the user refreshes manually. Protect existing work, other packages, and config. Report installation/build/validation/copy/runtime states separately; clarify headless blockers through platform comments or panels, not terminal prompts.
