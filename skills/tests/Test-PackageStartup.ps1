param([string]$RepositoryRoot = (Join-Path $PSScriptRoot '../..'))
$ErrorActionPreference = 'Stop'
$RepositoryRoot = (Resolve-Path -LiteralPath $RepositoryRoot).Path
$TemporaryRoot = Join-Path ([IO.Path]::GetTempPath()) ('plughub-startup-' + [guid]::NewGuid())
$Schema = Join-Path $RepositoryRoot 'config/schemas/packages.schema.json'
$Count = 0
try {
    New-Item -ItemType Directory -Path (Join-Path $TemporaryRoot 'dist') -Force | Out-Null
    # These fixtures check JSON and file paths; they do not simulate Revit or load DLLs.
    [IO.File]::WriteAllText((Join-Path $TemporaryRoot 'dist/Example.dll'), 'payload fixture')
    [IO.File]::WriteAllText((Join-Path $TemporaryRoot 'dist/Other.dll'), 'separate command fixture')
    $Cases = @(
        @{ Name = 'repository index'; Pass = $true; Edit = { $Manifest.indexVersion = 'V1.0.0' } },
        @{ Name = 'numeric index'; Pass = $false; SchemaReject = $true; Error = 'indexVersion'; Edit = { $Manifest.indexVersion = 1 } },
        @{ Name = 'blank index'; Pass = $false; Error = 'indexVersion'; Edit = { $Manifest.indexVersion = '' } },
        @{ Name = 'missing display name'; Pass = $false; SchemaReject = $true; Error = '.displayName'; Edit = { $Module.features[0].Remove('displayName') } },
        @{ Name = 'blank display name'; Pass = $false; Error = '.displayName'; Edit = { $Module.features[0].displayName = ' ' } },
        @{ Name = 'separate command DLL preserved on install'; Pass = $true; Edit = { $Module.features[0].commandAssembly = 'dist/Other.dll' } },
        @{ Name = 'missing command DLL'; Pass = $false; Error = '.commandAssembly'; Edit = { $Module.features[0].commandAssembly = 'dist/Missing.dll' } },
        @{ Name = 'invalid framework range'; Pass = $false; Error = '.frameworkVersionRange'; Edit = { $Module.frameworkVersionRange = 'not-a-range' } },
        @{ Name = 'future framework'; Pass = $false; Error = '99.0'; Edit = { $Manifest.frameworkVersionRange = '>=99.0' } },
        @{ Name = 'module overrides framework range'; Pass = $true; Edit = { $Manifest.frameworkVersionRange = '>=99.0'; $Module.frameworkVersionRange = '>=1.3 <2.0' } },
        @{ Name = 'omitted startup'; Pass = $true; Edit = {} },
        @{ Name = 'disabled startup'; Pass = $true; Edit = { $Module.autoStart = $false } },
        @{ Name = 'disabled with valid type'; Pass = $true; Edit = { $Module.autoStart = $false; $Module.startupType = 'Example.Startup' } },
        @{ Name = 'startup with command'; Pass = $true; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup' } },
        @{ Name = 'startup without buttons'; Pass = $true; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup'; $Module.features = @() } },
        @{ Name = 'empty inert module'; SchemaReject = $true; Pass = $false; Error = '.features'; Edit = { $Module.features = @() } },
        @{ Name = 'disabled empty module'; SchemaReject = $true; Pass = $false; Error = '.features'; Edit = { $Module.autoStart = $false; $Module.startupType = 'Example.Startup'; $Module.features = @() } },
        @{ Name = 'string autoStart'; SchemaReject = $true; Pass = $false; Error = '.autoStart'; Edit = { $Module.autoStart = 'true' } },
        @{ Name = 'number autoStart'; SchemaReject = $true; Pass = $false; Error = '.autoStart'; Edit = { $Module.autoStart = 1 } },
        @{ Name = 'null autoStart'; SchemaReject = $true; Pass = $false; Error = '.autoStart'; Edit = { $Module.autoStart = $null } },
        @{ Name = 'object autoStart'; SchemaReject = $true; Pass = $false; Error = '.autoStart'; Edit = { $Module.autoStart = @{ value = $true } } },
        @{ Name = 'missing startupType'; SchemaReject = $true; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $true } },
        @{ Name = 'legacy type is not startup'; SchemaReject = $true; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $true; $Module.type = 'Example.Startup' } },
        @{ Name = 'empty startupType'; SchemaReject = $true; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $true; $Module.startupType = '' } },
        @{ Name = 'short startupType'; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Startup' } },
        @{ Name = 'whitespace startupType'; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example. Startup' } },
        @{ Name = 'null startupType'; SchemaReject = $true; Pass = $false; Error = '.startupType'; Edit = { $Module.startupType = $null } },
        @{ Name = 'numeric startupType while disabled'; SchemaReject = $true; Pass = $false; Error = '.startupType'; Edit = { $Module.autoStart = $false; $Module.startupType = 1 } },
        @{ Name = 'missing features'; SchemaReject = $true; Pass = $false; Error = '.features'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup'; $Module.Remove('features') } },
        @{ Name = 'object features'; SchemaReject = $true; Pass = $false; Error = '.features'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup'; $Module.features = @{} } },
        @{ Name = 'missing assembly'; SchemaReject = $true; Pass = $false; Error = '.assembly'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup'; $Module.Remove('assembly') } },
        @{ Name = 'missing DLL'; Pass = $false; Error = '.assembly'; Edit = { $Module.assembly = 'dist/Missing.dll' } },
        @{ Name = 'escaping DLL'; Pass = $false; Error = '.assembly'; Edit = { $Module.assembly = '../Example.dll' } },
        @{ Name = 'startup does not replace commandType'; SchemaReject = $true; Pass = $false; Error = '.commandType'; Edit = { $Module.autoStart = $true; $Module.startupType = 'Example.Startup'; $Module.features[0].Remove('commandType') } },
        @{ Name = 'old module enabled'; Pass = $false; Error = '.enabled'; Edit = { $Module.enabled = $false } },
        @{ Name = 'old module visible'; Pass = $false; Error = '.visible'; Edit = { $Module.visible = $false } },
        @{ Name = 'old feature state'; Pass = $false; Error = '.defaultState'; Edit = { $Module.features[0].defaultState = 'Hidden' } },
        @{ Name = 'layout restriction retained'; Pass = $false; Error = '.buttonSize'; Edit = { $Module.features[0].buttonSize = 'large' } }
    )
    foreach ($Skill in @('plughub-package-authoring', 'plughub-package-authoring-en')) {
        # Verify each installation works without a sibling skill or the framework checkout.
        $Install = Join-Path $TemporaryRoot "$Skill/installed/$Skill"
        $Source = Join-Path $RepositoryRoot "skills/$Skill"
        Get-ChildItem -LiteralPath $Source -File -Recurse |
            Where-Object { [IO.Path]::GetRelativePath($Source, $_.FullName) -notmatch '(^|[\\/])(bin|obj)([\\/]|$)' } |
            ForEach-Object {
                $Copy = Join-Path $Install ([IO.Path]::GetRelativePath($Source, $_.FullName))
                New-Item -ItemType Directory -Path (Split-Path $Copy -Parent) -Force | Out-Null
                Copy-Item -LiteralPath $_.FullName -Destination $Copy
            }
        $Project = Join-Path $Install 'tools/PlugHub.PackageValidator/PlugHub.PackageValidator.csproj'
        $Build = & dotnet build $Project -c Release --nologo 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $Build" }
        $Validator = Join-Path (Split-Path $Project -Parent) 'bin/Release/net8.0/PlugHub.PackageValidator.dll'
        foreach ($Case in $Cases) {
            $Module = @{ id = 'example'; version = 'V1.0.0'; assembly = 'dist/Example.dll'; features = @(@{ id = 'example.run'; displayName = 'Run'; commandType = 'Example.Command' }) }
            $Manifest = @{ schemaVersion = '1.1'; revitVersions = @('2020'); frameworkVersionRange = '>=1.3.0'; modules = @($Module) }
            & $Case.Edit
            $Json = $Manifest | ConvertTo-Json -Depth 10
            if ($Case.Pass -or $Case.SchemaReject) {
                $Valid = Test-Json -Json $Json -SchemaFile $Schema -ErrorAction SilentlyContinue
                if ($Valid -ne $Case.Pass) { throw "Framework schema disagrees with $Skill / $($Case.Name)" }
            }
            [IO.File]::WriteAllText((Join-Path $TemporaryRoot 'Example.packages.json'), $Json)
            $Output = & dotnet $Validator $TemporaryRoot --manifest-only --framework-version 1.5.7 --manifest Example.packages.json 2>&1
            if (($LASTEXITCODE -eq 0) -ne $Case.Pass -or (-not $Case.Pass -and "$Output" -notmatch [regex]::Escape($Case.Error))) {
                throw "$Skill / $($Case.Name): unexpected result: $Output"
            }
            $Count++
        }
        & "$PSScriptRoot/Test-ContractExamples.ps1" -RepositoryRoot $RepositoryRoot -SkillRoot $Install -Validator $Validator
    }
    Write-Output "Package startup regression passed: $Count cases across both validators."
} finally {
    if (Test-Path -LiteralPath $TemporaryRoot) { Remove-Item -LiteralPath $TemporaryRoot -Recurse -Force }
}
