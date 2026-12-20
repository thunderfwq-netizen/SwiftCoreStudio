[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$appXaml = Join-Path $root 'src\SwiftCoreStudio\App.xaml'
$appCodePath = Join-Path $root 'src\SwiftCoreStudio\App.xaml.cs'
$manifest = Join-Path $root 'src\SwiftCoreStudio\app.manifest'
$installer = Join-Path $root 'installer\SwiftCoreStudio.iss'
$diagnostics = Join-Path $root 'src\SwiftCoreStudio\Services\StartupDiagnostics.cs'

foreach ($requiredPath in @($appXaml, $appCodePath, $manifest)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        throw "Required application source file was not found: $requiredPath"
    }
}

# This app scans user-selected Swift projects and is installed under LocalAppData.
# It must run as the signed-in user; actions needing elevation should request it
# separately rather than requiring administrator rights for every launch.
$manifestText = [System.IO.File]::ReadAllText($manifest)
if ($manifestText.Contains('name="SwiftCoreStudio.app"')) {
    $manifestText = $manifestText.Replace('name="SwiftCoreStudio.app"', 'name="t.Custos.app"')
    [System.IO.File]::WriteAllText($manifest, $manifestText, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'Application manifest identity renamed to t.Custos.app.'
}
$executionLevelPattern = '(?is)(<requestedExecutionLevel\b[^>]*\blevel\s*=\s*")([^"]+)(")'
$executionLevelMatches = [regex]::Matches($manifestText, $executionLevelPattern)
if ($executionLevelMatches.Count -ne 1) {
    throw "Expected exactly one requestedExecutionLevel element in app.manifest; found $($executionLevelMatches.Count)."
}
if ($executionLevelMatches[0].Groups[2].Value -ne 'asInvoker') {
    $manifestText = [regex]::Replace(
        $manifestText,
        $executionLevelPattern,
        [System.Text.RegularExpressions.MatchEvaluator]{
            param($match)
            $match.Groups[1].Value + 'asInvoker' + $match.Groups[3].Value
        },
        1
    )
    [System.IO.File]::WriteAllText($manifest, $manifestText, [System.Text.UTF8Encoding]::new($false))

    # Read the file back and fail immediately if the intended level was not persisted.
    $verifiedManifest = [System.IO.File]::ReadAllText($manifest)
    $verifiedMatches = [regex]::Matches($verifiedManifest, $executionLevelPattern)
    if ($verifiedMatches.Count -ne 1 -or $verifiedMatches[0].Groups[2].Value -ne 'asInvoker') {
        throw 'Could not verify requestedExecutionLevel=asInvoker in app.manifest.'
    }
    Write-Host 'Verified application execution level: asInvoker.'
}
else {
    Write-Host 'Application already uses asInvoker.'
}

# Add WinUI default control resources without discarding existing app resources.
$xaml = [System.IO.File]::ReadAllText($appXaml)
if ($xaml -notmatch '<XamlControlsResources\b') {
    $resourceLine = '            <XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />'
    $mergedPattern = '(?is)(<ResourceDictionary\.MergedDictionaries\b[^>]*>)'

    if ([regex]::IsMatch($xaml, $mergedPattern)) {
        $xaml = ([regex]::new($mergedPattern)).Replace(
            $xaml,
            [System.Text.RegularExpressions.MatchEvaluator]{
                param($match)
                $match.Value + [Environment]::NewLine + $resourceLine
            },
            1
        )
    }
    else {
        $dictionaryPattern = '(?is)(<ResourceDictionary(?:\s[^>]*)?>)'
        if (-not [regex]::IsMatch($xaml, $dictionaryPattern)) {
            throw 'App.xaml has no ResourceDictionary for WinUI control resources.'
        }

        $xaml = ([regex]::new($dictionaryPattern)).Replace(
            $xaml,
            [System.Text.RegularExpressions.MatchEvaluator]{
                param($match)
                $match.Value + [Environment]::NewLine +
                '            <ResourceDictionary.MergedDictionaries>' + [Environment]::NewLine +
                $resourceLine + [Environment]::NewLine +
                '            </ResourceDictionary.MergedDictionaries>'
            },
            1
        )
    }

    [System.IO.File]::WriteAllText($appXaml, $xaml, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'XamlControlsResources merged into App.xaml.'
}
else {
    Write-Host 'XamlControlsResources already exists.'
}

# Write additive diagnostics, including WinUI's application-level exception event.
$diagnosticsDir = Split-Path -Parent $diagnostics
New-Item -ItemType Directory -Path $diagnosticsDir -Force | Out-Null
$diagnosticsSource = @'
using System;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;

namespace SwiftCoreStudio;

internal static class StartupDiagnostics
{
    internal static void Attach(Application application)
    {
        application.UnhandledException += (_, args) =>
            Write("Application.UnhandledException", args.Exception?.ToString());
    }

    [ModuleInitializer]
    internal static void Initialize()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Write("AppDomain.UnhandledException", args.ExceptionObject?.ToString());

        TaskScheduler.UnobservedTaskException += (_, args) =>
            Write("TaskScheduler.UnobservedTaskException", args.Exception.ToString());
    }

    private static void Write(string source, string? details)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "t'Custos");
            Directory.CreateDirectory(directory);

            var path = Path.Combine(directory, "startup-crash.log");
            var entry = new StringBuilder()
                .AppendLine("[" + DateTimeOffset.Now.ToString("O") + "] " + source)
                .AppendLine(details ?? "(no exception details)")
                .AppendLine(new string('-', 60))
                .ToString();

            File.AppendAllText(path, entry, new UTF8Encoding(false));
        }
        catch
        {
            // Diagnostics must never mask the original failure.
        }
    }
}
'@
[System.IO.File]::WriteAllText($diagnostics, $diagnosticsSource, [System.Text.UTF8Encoding]::new($false))

# Hook the diagnostic listener immediately after the existing App initializes.
$appCode = [System.IO.File]::ReadAllText($appCodePath)
if ($appCode -notmatch 'StartupDiagnostics\.Attach\(this\)') {
    $initializePattern = "(?m)^(?<indent>[ \t]*)InitializeComponent\(\);[ \t]*$"
    $initializeMatches = [regex]::Matches($appCode, $initializePattern)
    if ($initializeMatches.Count -ne 1) {
        throw "Expected exactly one InitializeComponent call in App.xaml.cs; found $($initializeMatches.Count)."
    }

    $appCode = ([regex]::new($initializePattern)).Replace(
        $appCode,
        [System.Text.RegularExpressions.MatchEvaluator]{
            param($match)
            $match.Value + [Environment]::NewLine +
                $match.Groups['indent'].Value + 'StartupDiagnostics.Attach(this);'
        },
        1
    )
    [System.IO.File]::WriteAllText($appCodePath, $appCode, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'WinUI exception diagnostics attached to the existing App constructor.'
}
else {
    Write-Host 'WinUI exception diagnostics already attached.'
}

# Preserve installer configuration; only add a known working directory.
if (Test-Path -LiteralPath $installer) {
    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($line in [System.IO.File]::ReadAllLines($installer)) {
        $updatedLine = $line
        $isShortcut = $updatedLine -match '^\s*Name:\s*"\{auto(programs|desktop)\}'
        $isLaunchEntry = $updatedLine -match '^\s*Filename:\s*".*\{app\}'

        if (($isShortcut -or $isLaunchEntry) -and $updatedLine -notmatch '\bWorkingDir\s*:') {
            $updatedLine = $updatedLine.TrimEnd() + '; WorkingDir: "{app}"'
        }
        $lines.Add($updatedLine)
    }
    [System.IO.File]::WriteAllLines($installer, $lines, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'Installer shortcut and launch working directories verified.'
}
else {
    Write-Warning "Installer script not found; working-directory adjustment skipped: $installer"
}

Write-Host 'WinUI startup fixes applied.'
