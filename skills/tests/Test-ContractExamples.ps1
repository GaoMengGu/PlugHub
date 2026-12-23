param(
    [Parameter(Mandatory)][string]$RepositoryRoot,
    [Parameter(Mandatory)][string]$SkillRoot,
    [Parameter(Mandatory)][string]$Validator
)
$ErrorActionPreference = 'Stop'

function Read-ExampleBlocks([string]$File, [string]$Language, [int]$Count) {
    $Text = Get-Content -LiteralPath (Join-Path $SkillRoot "references/$File") -Raw
    $Blocks = [regex]::Matches($Text, ('(?ms)^```' + $Language + '\r?\n(.*?)^```'))
    if ($Blocks.Count -ne $Count) { throw "Expected $Count $Language examples in $File" }
    foreach ($Block in $Blocks) { $Block.Groups[1].Value }
}

# Build the actual examples against this checkout's Contracts and Revit reference version.
$Example = Join-Path (Split-Path $SkillRoot -Parent) 'example'
New-Item -ItemType Directory -Path $Example | Out-Null
$Project = Read-ExampleBlocks 'authoring-playbook.md' 'xml' 1
$Descriptor, $Command = Read-ExampleBlocks 'authoring-playbook.md' 'csharp' 2
[IO.File]::WriteAllText((Join-Path $Example 'Example.csproj'), $Project)
[IO.File]::WriteAllText((Join-Path $Example 'Descriptor.cs'), $Descriptor)
[IO.File]::WriteAllText((Join-Path $Example 'Command.cs'), $Command)
# Compile actual event entry points and negative fixtures alongside the guide.
$Events = @'
using Autodesk.Revit.UI;
namespace PlugHub.ExampleEvents {
    public class Startup : IExternalApplication {
        public Result OnStartup(UIControlledApplication app) => Result.Succeeded;
        public Result OnShutdown(UIControlledApplication app) => Result.Succeeded;
    }
    public abstract class AbstractStartup : Startup { }
    public class ConstructorRequired : Startup { public ConstructorRequired(int key) { } }
}
namespace Example.EventPackage {
    public class Startup : PlugHub.ExampleEvents.Startup { }
}
'@
[IO.File]::WriteAllText((Join-Path $Example 'Events.cs'), $Events)
Copy-Item -LiteralPath (Join-Path $RepositoryRoot 'build/Directory.Build.props') -Destination $Example
dotnet build (Join-Path $Example 'Example.csproj') -c Release --nologo -m:1 "-p:PlugHubRoot=$RepositoryRoot" -p:RevitApiReferenceMode=NuGet
if ($LASTEXITCODE -ne 0) { throw "Cannot compile the authoring playbook in $SkillRoot" }

$PackageSchema = Join-Path $RepositoryRoot 'config/schemas/packages.schema.json'
$SourceSchema = Join-Path $RepositoryRoot 'config/schemas/sources.schema.json'
$Manifest, $Event, $Local, $Cloud = Read-ExampleBlocks 'plughub-package-contract.md' 'json' 4
$Sources = @{
    schemaVersion = '1.0'
    modules = @()
    moduleSources = @(ConvertFrom-Json $Local)
    repositories = @(ConvertFrom-Json $Cloud)
}
if (!(Test-Json -Json ($Sources | ConvertTo-Json -Depth 10) -SchemaFile $SourceSchema)) { throw 'Invalid source examples.' }

$EventManifest = ConvertFrom-Json $Manifest
$EventManifest.modules = @(ConvertFrom-Json $Event)
$Startup = Get-Content -Raw -LiteralPath (Join-Path $RepositoryRoot 'config/startup-package.example.json')
New-Item -ItemType Directory -Path "$Example/dist", "$Example/icons" | Out-Null
Copy-Item -LiteralPath "$Example/bin/Release/PlugHub.ExampleTool.dll" -Destination "$Example/dist"
foreach ($Path in 'dist/PlugHub.ExampleEvents.dll', 'dist/Example.EventPackage.dll') {
    Copy-Item -LiteralPath "$Example/bin/Release/PlugHub.ExampleTool.dll" -Destination (Join-Path $Example $Path)
}
[IO.File]::WriteAllText((Join-Path $Example 'icons/example-tool.png'), 'fixture')
foreach ($Json in @($Manifest, ($EventManifest | ConvertTo-Json -Depth 10), $Startup)) {
    if (!(Test-Json -Json $Json -SchemaFile $PackageSchema)) { throw 'Invalid package example.' }
    [IO.File]::WriteAllText((Join-Path $Example 'packages.json'), $Json)
    & dotnet $Validator $Example --framework-version V1.5.7
    if ($LASTEXITCODE -ne 0) { throw "Package example rejected by $Validator" }
}
foreach ($Wrong in 'PlugHub.ExampleEvents.AbstractStartup', 'PlugHub.ExampleEvents.ConstructorRequired',
    'PlugHub.ExampleTool.RunExampleCommand', 'PlugHub.ExampleEvents.Missing') {
    $EventManifest.modules[0].startupType = $Wrong
    [IO.File]::WriteAllText((Join-Path $Example 'packages.json'), ($EventManifest | ConvertTo-Json -Depth 10))
    $Result = & dotnet $Validator $Example 2>&1
    if ($LASTEXITCODE -eq 0 -or "$Result" -notmatch 'IExternalApplication') { throw "Missed invalid startup type $Wrong" }
}
$WrongCommand = ConvertFrom-Json $Manifest
$WrongCommand.modules[0].features[0].commandType = 'PlugHub.ExampleEvents.Startup'
[IO.File]::WriteAllText((Join-Path $Example 'packages.json'), ($WrongCommand | ConvertTo-Json -Depth 10))
$Result = & dotnet $Validator $Example 2>&1
if ($LASTEXITCODE -eq 0 -or "$Result" -notmatch 'IExternalCommand') { throw 'Missed a mismatched command type.' }
# Compile a private dependency reference that is deliberately missing from the payload.
$Dependent = Join-Path $Example 'dependent'
New-Item -ItemType Directory -Path $Dependent | Out-Null
$ProjectWithDependency = $Project.Replace('PlugHub.ExampleTool', 'DependentPlugin').Replace('</Project>', @'
  <ItemGroup>
    <Reference Include="PlugHub.ExampleTool">
      <HintPath>../bin/Release/PlugHub.ExampleTool.dll</HintPath>
    </Reference>
  </ItemGroup>
</Project>
'@)
[IO.File]::WriteAllText("$Dependent/Dependent.csproj", $ProjectWithDependency)
[IO.File]::WriteAllText("$Dependent/Command.cs", $Command + [Environment]::NewLine + "public class RequiresTool { public PlugHub.ExampleTool.ExampleToolModule? Tool { get; set; } }")
dotnet build "$Dependent/Dependent.csproj" -c Release --nologo -m:1 "-p:PlugHubRoot=$RepositoryRoot" -p:RevitApiReferenceMode=NuGet
if ($LASTEXITCODE -ne 0) { throw 'Cannot compile the missing-dependency fixture.' }
New-Item -ItemType Directory -Path "$Example/dist/dep" | Out-Null
Copy-Item -LiteralPath "$Dependent/bin/Release/DependentPlugin.dll" -Destination "$Example/dist/dep"
[IO.File]::WriteAllText("$Example/packages.json", $Manifest.Replace('dist/PlugHub.ExampleTool.dll', 'dist/dep/DependentPlugin.dll'))
$Result = & dotnet $Validator $Example 2>&1
if ($LASTEXITCODE -eq 0 -or "$Result" -notmatch 'PlugHub.ExampleTool.dll') { throw "Missed a missing dependency. $Result" }
[IO.File]::WriteAllText((Join-Path $Example 'dist/PlugHub.ExampleTool.dll'), 'invalid')
[IO.File]::WriteAllText((Join-Path $Example 'packages.json'), $Manifest)
$Result = & dotnet $Validator $Example 2>&1
if ($LASTEXITCODE -eq 0 -or "$Result" -notmatch 'DLL') { throw 'Missed an invalid DLL.' }
