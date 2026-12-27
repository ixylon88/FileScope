<#
.SYNOPSIS
Builds both Windows applications twice from HEAD and compares their Release packages.
.DESCRIPTION
Uses two detached worktrees with different paths and checkout settings.
-ComparePublished reuses the four packages built by CI as the first set.
A failed comparison leaves the new worktrees available for inspection.
.EXAMPLE
.\scripts\Test-ReproducibleBuild.ps1 -Runtime win-x64
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64', 'win-x86')][string]$Runtime = 'win-x64',
    [switch]$ComparePublished,
    [switch]$NoColor
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$source = Split-Path $PSScriptRoot -Parent
. (Join-Path $source 'build/ScriptSupport.ps1') -NoColor:$NoColor
$Runtime = $Runtime.ToLowerInvariant()
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('FS-' + [Guid]::NewGuid().ToString('N').Substring(0, 10))
$checkouts = @{}
$builds = @()
$verified = $false
Push-Location $source
try {
    $commit = git rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or (git rev-parse --is-shallow-repository) -cne 'false') {
        throw 'Use a complete Git checkout with tags for MinVer.'
    }
    Write-BuildMessage "Compare Windows packages | $commit | $Runtime" -Kind Header
    if ($ComparePublished) { $builds += $source }
    [void][IO.Directory]::CreateDirectory($temporary)
    while ($builds.Count -lt 2) {
        $alt = $builds.Count -eq 1
        $name = if ($alt) { 'second checkout' } else { 'a' }
        $tree = Join-Path $temporary $name
        $auto = if ($alt) { 'false' } else { 'true' }
        git -c "core.autocrlf=$auto" worktree add --quiet --detach $tree $commit
        if ($LASTEXITCODE -ne 0) { throw "Cannot create checkout $tree." }
        $checkouts[$tree] = $auto
        $builds += $tree
        foreach ($app in 'FileScope', 'DuplicateFinder') {
            foreach ($standalone in $false, $true) {
                & (Join-Path $tree 'Build.ps1') -Application $app -Runtime $Runtime -Package `
                    -SelfContained:$standalone -NoColor:$NoColor
            }
        }
    }

    $tool = Join-Path $builds[0] 'build/Package.cs'
    Invoke-DotNet -Name 'Package regression checks' -Arguments @('run', '--file', $tool, '--', 'test')
    Invoke-DotNet -Name 'Compare packages' -Arguments @('run', '--file', $tool, '--',
        'compare', $builds[0], $builds[1], $Runtime)

    $output = Join-Path $source 'artifacts/packages'
    if (-not $ComparePublished) {
        [void][IO.Directory]::CreateDirectory($output)
        Get-ChildItem -LiteralPath (Join-Path $builds[0] 'artifacts/packages') -File |
            Copy-Item -Destination $output -Force
    }
    $diagnostics = $env:FileScopeCrashDiagnostics -eq 'true'
    $sdk = dotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'SDK discovery failed.' }
    $report = Join-Path $output "$Runtime-comparison.txt"
    $record = @("Commit $commit", "Runtime $Runtime", "SDK $sdk", "FileScopeCrashDiagnostics $diagnostics")
    foreach ($app in 'FileScope', 'DuplicateFinder') {
        $assembly = Join-Path $builds[0] "artifacts/publish/$app/$Runtime/$app.App.dll"
        $record += "$app $([Diagnostics.FileVersionInfo]::GetVersionInfo($assembly).ProductVersion)"
        foreach ($mode in 'framework-dependent', 'self-contained') {
            $checksum = Join-Path $output "$app-$Runtime-$mode.zip.sha256"
            $record += [IO.File]::ReadAllText($checksum).TrimEnd()
        }
    }
    [IO.File]::WriteAllLines($report, [string[]]$record, [Text.UTF8Encoding]::new($false))
    $verified = $true
    Write-BuildMessage "Reproducible packages verified | $report" -Kind Success
}
finally {
    if ($verified) {
        foreach ($tree in $checkouts.Keys) {
            # Use the same line-ending policy for Git's clean-worktree check.
            git -c "core.autocrlf=$($checkouts[$tree])" worktree remove $tree
            if ($LASTEXITCODE -ne 0) { Write-Warning "Checkout retained at $tree" }
        }
        if ([IO.Directory]::GetFileSystemEntries($temporary).Length -eq 0) { [IO.Directory]::Delete($temporary) }
    }
    elseif ($checkouts.Count -gt 0) {
        foreach ($tree in $checkouts.Keys) {
            Write-Warning "Build retained. After inspection: git -c core.autocrlf=$($checkouts[$tree]) worktree remove `"$tree`""
        }
    }
    Pop-Location
}
