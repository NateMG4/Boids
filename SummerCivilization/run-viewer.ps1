param(
    [string]$GodotPath = $env:GODOT4,
    [switch]$Offline
)
$ErrorActionPreference = 'Stop'
if (-not $GodotPath) {
    $flightBundled = Join-Path $PSScriptRoot '.tools/godot/Godot_v4.3-stable_mono_win64/Godot_v4.3-stable_mono_win64.exe'
    if (Test-Path -LiteralPath $flightBundled) { $GodotPath = $flightBundled }
    else {
        $flightCommand = Get-Command godot -ErrorAction SilentlyContinue
        if ($flightCommand) { $GodotPath = $flightCommand.Source }
    }
}
if (-not $GodotPath) { throw 'Set GODOT4 or pass -GodotPath pointing to the Godot 4.3 .NET executable.' }
$flightBuildArgs = @('build', (Join-Path $PSScriptRoot 'Viewer/SummerCivilization.Viewer.csproj'), '-c', 'Debug')
if ($Offline) { $flightBuildArgs += '-p:NuGetAudit=false' }
& dotnet @flightBuildArgs
if ($LASTEXITCODE -ne 0) { throw 'Viewer build failed.' }
$flightArtifacts = Join-Path $PSScriptRoot 'artifacts'
New-Item -ItemType Directory -Path $flightArtifacts -Force | Out-Null
# Godot 4.3 on Windows requires a fully qualified path here; relative log paths may fail.
& $GodotPath --path (Join-Path $PSScriptRoot 'Viewer') --log-file (Join-Path $flightArtifacts 'viewer.log')
