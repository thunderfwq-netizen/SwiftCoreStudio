[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$appXaml = Join-Path $root 'src\SwiftCoreStudio\App.xaml'
$installer = Join-Path $root 'installer\SwiftCoreStudio.iss'
$diagnostics = Join-Path $root 'src\SwiftCoreStudio\Services\StartupDiagnostics.cs'

if (-not (Test-Path -LiteralPath $appXaml)) {
    throw "WinUI application resource file was not found: $appXaml"
}

# The application scans files available to the current user and is installed
# under LocalAppData. It must not require elevation just to launch from Setup.
$manifest = Join-Path $root 'src\SwiftCoreStudio\app.manifest'
if (-not (Test-Path -LiteralPath $manifest)) {
    throw "Application manifest was not found: $manifest"
}
$manifestText = [System.IO.File]::ReadAllText($manifest)
$executionLevelPattern = "(?is)(<requestedExecutionLevel\b[^>]*\blevel\s*=\s*)([""'])([^""']+)([""'])"
$executionLevelMatches = [regex]::Matches($manifestText, $executionLevelPattern)
if ($executionLevelMatches.Count -ne 1) {
    throw "Expected exactly one requestedExecutionLevel element in app.manifest; found $($executionLevelMatches.Count)."
}
if ($executionLevelMatches[0].Groups[3].Value -ne 'asInvoker') {
    $manifestText = [regex]::Replace(
        $manifestText,
        $executionLevelPattern,
        [System.Text.RegularExpressions.MatchEvaluator]{
            param($match)
            $match.Groups[1].Value + $match.Groups[2].Value + 'asInvoker' + $match.Groups[4].Value
        },
        1
    )
    [System.IO.File]::WriteAllText($manifest, $manifestText, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'Changed application execution level to asInvoker to prevent installer launch error 740.'
}
else {
    Write-Host 'Application already uses asInvoker; no manifest change was needed.'
}

# Add WinUI's default control resources without replacing the project's
# existing brushes, styles, merged dictionaries, or theme resources.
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
            throw 'App.xaml has no ResourceDictionary into which WinUI control resources can be merged.'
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
    Write-Host 'Merged XamlControlsResources into the existing App.xaml resource dictionary.'
}
else {
    Write-Host 'XamlControlsResources already exists; App.xaml was left unchanged.'
}

# Additive crash diagnostics. This deliberately does not replace App.xaml.cs
# or interfere with the existing application lifecycle implementation.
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
                "SwiftCoreStudio");
            Directory.CreateDirectory(directory);

            var path = Path.Combine(directory, "startup-crash.log");
            var entry = new StringBuilder()
                .AppendLine($"[{DateTimeOffset.Now:O}] {source}")
                .AppendLine(details ?? "(no exception details)")
                .AppendLine(new string('-', 60))
                .ToString();

            File.AppendAllText(path, entry, new UTF8Encoding(false));
        }
        catch
        {
            // Diagnostics must never hide or replace the original failure.
        }
    }
}
'@
[System.IO.File]::WriteAllText($diagnostics, $diagnosticsSource, [System.Text.UTF8Encoding]::new($false))

# Attach diagnostics to WinUI's own exception channel without replacing the
# existing App class or changing its window startup behaviour.
$appCodePath = Join-Path $root 'src\SwiftCoreStudio\App.xaml.cs'
if (-not (Test-Path -LiteralPath $appCodePath)) {
    throw "Application code-behind was not found: $appCodePath"
}
$appCode = [System.IO.File]::ReadAllText($appCodePath)
if ($appCode -notmatch 'StartupDiagnostics\.Attach\(this\)') {
    $initializePattern = '(?m)^(?<indent>[ \t]*)InitializeComponent\(\);[ \t]*# Keep the installer changes additive: preserve its AppId, language, icon,
# tasks, compression settings, and all existing installation behaviour.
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
    Write-Host 'Verified installer shortcuts and post-install launch working directories.'
}
else {
    Write-Warning "Installer script was not found at $installer; working-directory adjustment was skipped."
}

Write-Host 'WinUI startup fixes applied without replacing the existing App.xaml.cs or installer configuration.'

    $initializeMatches = [regex]::Matches($appCode, $initializePattern)
    if ($initializeMatches.Count -ne 1) {
        throw "Expected exactly one InitializeComponent call in App.xaml.cs; found $($initializeMatches.Count)."
    }
    $appCode = [regex]::Replace(
        $appCode,
        $initializePattern,
        [System.Text.RegularExpressions.MatchEvaluator]{
            param($match)
            $match.Value + [Environment]::NewLine + $match.Groups['indent'].Value + 'StartupDiagnostics.Attach(this);'
        },
        1
    )
    [System.IO.File]::WriteAllText($appCodePath, $appCode, [System.Text.UTF8Encoding]::new($false))
    Write-Host 'Attached WinUI unhandled-exception diagnostics to the existing App constructor.'
}
else {
    Write-Host 'WinUI unhandled-exception diagnostics are already attached.'
}

# Keep the installer changes additive: preserve its AppId, language, icon,
# tasks, compression settings, and all existing installation behaviour.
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
    Write-Host 'Verified installer shortcuts and post-install launch working directories.'
}
else {
    Write-Warning "Installer script was not found at $installer; working-directory adjustment was skipped."
}

Write-Host 'WinUI startup fixes applied without replacing the existing App.xaml.cs or installer configuration.'
