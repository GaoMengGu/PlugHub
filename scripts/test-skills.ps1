#Requires -Version 7.4
param([switch]$SyncValidator)

$ErrorActionPreference = 'Stop'
$Root = Split-Path $PSScriptRoot -Parent
$Skills = Join-Path $Root 'skills'
$Tools = 'tools/PlugHub.PackageValidator'
$Source = Join-Path $Skills "plughub-package-authoring/$Tools"
$Versions = Join-Path $Root 'src/PlugHub.Framework/Packages/PackageVersions.cs'
$License = Join-Path $Root 'LICENSE'

function Read-NormalizedText([string]$Path) {
    return [IO.File]::ReadAllText($Path).Replace("`r`n", "`n")
}

foreach ($Skill in 'plughub-package-authoring', 'plughub-package-authoring-en') {
    $Directory = Join-Path $Skills $Skill
    if ($SyncValidator) {
        # Both language directories must work when installed alone.
        [IO.File]::WriteAllText("$Directory/$Tools/PackageVersions.cs", (Read-NormalizedText $Versions))
        Copy-Item -LiteralPath $License -Destination "$Directory/LICENSE"
        if ($Skill -eq 'plughub-package-authoring-en') {
            foreach ($Name in 'Program.cs', 'AssemblyInspection.cs') {
                Copy-Item -LiteralPath "$Source/$Name" -Destination "$Directory/$Tools/$Name"
            }
        }
    }
    if ((Read-NormalizedText $Versions) -cne (Read-NormalizedText "$Directory/$Tools/PackageVersions.cs") -or
        (Read-NormalizedText $License) -cne (Read-NormalizedText "$Directory/LICENSE")) {
        throw "Framework version logic or license differs in $Skill. Run scripts/test-skills.ps1 -SyncValidator."
    }
}

dotnet build (Join-Path $Skills 'src/PlugHub.PackagesSkill.StaticValidation') -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build of the skill repository validator failed.' }
& "$Skills/tests/Test-LocalWorkflow.ps1" -RepositoryRoot $Root
& "$Skills/tests/Test-PackageStartup.ps1" -RepositoryRoot $Root
