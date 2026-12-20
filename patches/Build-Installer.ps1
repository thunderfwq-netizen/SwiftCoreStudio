[CmdletBinding()]
param(
    [ValidateSet('win-x64','win-arm64')]
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\SwiftCoreStudio\SwiftCoreStudio.csproj'
$publish = Join-Path $root 'artifacts\publish'
$iss = Join-Path $root 'installer\SwiftCoreStudio.iss'

if (-not $IsWindows -and $env:OS -ne 'Windows_NT') {
    throw 'This release script must run on Windows 11. WinUI 3 cannot be packaged on Linux.'
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw '.NET 10 SDK is required to build the Windows application.' }

$version = (& dotnet --version).Trim()
if ($LASTEXITCODE -ne 0 -or $version -notmatch '^10\.0\.') {
    throw "Expected .NET 10 SDK (global.json pins 10.0.405). Detected: $version"
}

$isccCandidates = @(
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
) | Where-Object { $_ -and (Test-Path $_) }
$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    throw 'Inno Setup 6 compiler (ISCC.exe) not found. Install it on the build machine, then run this script again.'
}

if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

Write-Host 'Restoring and publishing SwiftCore Studio...' -ForegroundColor Cyan
& dotnet publish $project -c Release -r $Runtime --self-contained true `
    -p:WindowsPackageType=None `
    -p:WindowsAppSDKSelfContained=true `
    -p:EnableMsixTooling=true `
    -p:SelfContained=true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:PublishReadyToRun=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed. See build output above.' }

Write-Host 'Creating the single-file installer...' -ForegroundColor Cyan
& $iscc $iss
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup packaging failed. See compiler output above.' }

$setup = Join-Path $root 'artifacts\SwiftCoreStudioSetup.exe'
if (-not (Test-Path $setup)) { throw 'Installer output was not created.' }
Write-Host "Done: $setup" -ForegroundColor Green
