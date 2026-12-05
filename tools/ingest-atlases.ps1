# One-time ingestion: extract Rain World's player atlases from a local install
# into assets\ingested\*.simmatlas, then rebuild so they are embedded in the exe.
#
#   .\tools\ingest-atlases.ps1
#   .\tools\ingest-atlases.ps1 -RainWorld "D:\Games\Rain World"
#
# After this, SlugcatInMyMonitor.exe draws the original sprites without reading
# (or needing) the game install. To undo, delete assets\ingested\ and
# src\RainWorldDesktopPet\obj\, then build: an incremental build does not notice
# removed resource files and would keep the old ones embedded.
param(
    [string]$RainWorld,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $repoRoot "artifacts\$Configuration\SlugcatInMyMonitor.exe"
$outputDirectory = Join-Path $repoRoot 'assets\ingested'
$buildArgs = @{ Configuration = $Configuration; SkipTests = $true }
if (-not (Get-Command vswhere -ErrorAction SilentlyContinue) -and
    -not (Test-Path (Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'))) {
    $buildArgs.SkipNative = $true
}

# 1. The ingestion code lives in the app itself (IngestedAtlasStore), so build first.
if (-not (Test-Path -LiteralPath $exe)) {
    & (Join-Path $repoRoot 'build.ps1') @buildArgs
}

# 2. Run the ingestion in a child process: loading the exe into this session would
#    lock the file and make the rebuild in step 3 fail.
$script = {
    param($exe, $outputDirectory, $rainWorld)
    $ErrorActionPreference = 'Stop'
    [void][Reflection.Assembly]::LoadFrom($exe)
    $installation = (New-Object RainWorldDesktopPet.RainWorld.RainWorldLocator).Locate($rainWorld)
    if ($null -eq $installation) { throw 'Rain World installation not found. Pass -RainWorld <folder>.' }
    Write-Host "Reading $($installation.ResourcesAssetsPath)"
    Write-Host ([RainWorldDesktopPet.RainWorld.IngestedAtlasStore]::Ingest($installation, $outputDirectory))
}
& powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $script -args $exe, $outputDirectory, $RainWorld
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

# 3. Rebuild so the project's EmbeddedResource item picks up the new files.
& (Join-Path $repoRoot 'build.ps1') @buildArgs
