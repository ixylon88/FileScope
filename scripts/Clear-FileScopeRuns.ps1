<#
.SYNOPSIS
Previews or deletes completed CI runs for ixylon88/FileScope, keeping CI #115.
.DESCRIPTION
Sign in to github.com with the GitHub CLI (gh). You can run this script without
a local clone. It always targets ixylon88/FileScope, even when run from a fork.

By default, the script only shows a preview. It selects every completed CI run
except #115, including the latest successful build on dev. If any CI run is
active, the script refuses to delete runs.

Deleting a run permanently removes its logs and artifacts. Links to the run
stop working. If a request fails, earlier deletions may already have succeeded.
Run the preview again before retrying.

CI #115 provided both test reports for v1.0.0. The script keeps that run and
leaves all other workflows, including Release, untouched. It also preserves
releases, release assets, tags and caches.
.PARAMETER Delete
Shows the selection and asks you to type ixylon88/FileScope to confirm deletion.
.EXAMPLE
.\scripts\Clear-FileScopeRuns.ps1
.EXAMPLE
.\scripts\Clear-FileScopeRuns.ps1 -Delete
#>
#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Delete)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

$repository = 'ixylon88/FileScope'
$repositoryId = '1444525102'
$workflowId = '416455536'
$workflowPath = '.github/workflows/ci.yml'
$protectedId = '46400421564'  # CI #115 provided both test reports for v1.0.0.
$api = "repos/$repository"
$ciRuns = "$api/actions/workflows/$workflowId/runs"
$runFields = '[.id, .workflow_id, .run_number, .run_attempt, .status, .path] | @tsv'

function Invoke-FileScopeApi {
    param([string[]]$Arguments)

    $result = & gh api --hostname github.com @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "GitHub CLI exited with code $LASTEXITCODE. Run gh auth status and check your Actions permissions."
    }
    return $result
}

function Get-FileScopeCiSnapshot {
    # Read all pages before deleting any runs. Deletions shift the page boundaries.
    $expected = Invoke-FileScopeApi @($ciRuns, '--jq', '.total_count')
    if ("$expected" -notmatch '^[0-9]+$') { throw 'Missing or invalid CI run count.' }
    $rows = @(Invoke-FileScopeApi @(
        "$($ciRuns)?per_page=100", '--paginate', '--jq', ".workflow_runs[] | $runFields"
    ))
    if ($rows.Count -ne [long]$expected) { throw 'The list of CI runs is incomplete or has changed. Run the preview again.' }

    $seen = @{}
    $runs = foreach ($row in $rows) {
        if ($row -cnotmatch '^([1-9][0-9]*)\t([0-9]+)\t([1-9][0-9]*)\t[1-9][0-9]*\t([a-z_]+)\t([^\t]+)$') {
            throw 'Invalid entry in the list of CI runs.'
        }
        $id = $Matches[1]
        $number = [long]$Matches[3]
        if ($Matches[2] -cne $workflowId -or $Matches[5] -cne $workflowPath) {
            throw "Unexpected workflow for run $id."
        }
        if ($seen.ContainsKey($id)) { throw "Duplicate run ID $id. Run the preview again." }
        $seen[$id] = $true
        if (($id -ceq $protectedId) -xor ($number -eq 115)) {
            throw 'The run number and ID do not match the protected CI run #115.'
        }
        [pscustomobject]@{ Id = $id; Number = $number; Status = $Matches[4]; Record = $row }
    }
    $runs | Sort-Object Number
}

$identity = Invoke-FileScopeApi @($api, '--jq', '[.id, .full_name] | @tsv')
if ("$identity" -cne "$repositoryId`t$repository") { throw 'Unexpected repository.' }
$workflow = Invoke-FileScopeApi @("$api/actions/workflows/ci.yml", '--jq', '[.id, .path] | @tsv')
if ("$workflow" -cne "$workflowId`t$workflowPath") { throw 'Unexpected CI workflow.' }

$runs = @(Get-FileScopeCiSnapshot)
$active = @($runs | Where-Object { $_.Status -cne 'completed' })
$keep = @($runs | Where-Object { $_.Id -ceq $protectedId })
$targets = @($runs | Where-Object { $_.Id -cne $protectedId -and $_.Status -ceq 'completed' })

Write-Host "$repository | CI runs $($runs.Count) | Active $($active.Count) | Protected $($keep.Count) | Selected for deletion $($targets.Count)"
if ($keep.Count) { Write-Host 'The script will keep CI #115 (v1.0.0).' }
else { Write-Warning 'CI #115 is missing from the list of runs.' }
Write-Host 'Release and all other workflows are unaffected.'
if ($Delete -and $active.Count) { throw 'CI is still running. Try again later. No runs were deleted.' }
if ($targets.Count -eq 0) { return }

# Use artifact metadata only to report sizes and counts. The list of CI runs determines what to delete.
$targetIds = @{}
foreach ($run in $targets) { $targetIds[$run.Id] = $true }
$artifacts = @(Invoke-FileScopeApi @(
    "$api/actions/artifacts?per_page=100", '--paginate', '--jq',
    '.artifacts[] | select(.expired == false and .workflow_run.id != null) | [.workflow_run.id, .size_in_bytes] | @tsv'
))
$count = 0
[long]$bytes = 0
foreach ($line in $artifacts) {
    if ($line -cnotmatch '^([0-9]+)\t([0-9]+)$') { throw 'Invalid artifact entry.' }
    if ($targetIds.ContainsKey($Matches[1])) {
        $count++
        $bytes += [long]$Matches[2]
    }
}
Write-Host ('Selected for deletion | CI #' + ($targets.Number -join ', #'))
Write-Host ('Artifacts | Count {0} | Total {1:N2} GB' -f $count, ($bytes / 1e9))

if (-not $Delete) {
    Write-Host 'Preview only. Run again with -Delete to confirm deletion.'
    return
}
Write-Warning "This permanently deletes the selected runs ($($targets.Count)), logs and artifacts. Even the latest successful dev build can be deleted."
$answer = Read-Host "Type $repository exactly to confirm deletion"
if ($answer -cne $repository) { throw 'Cancelled. No runs were deleted.' }

$current = @(Get-FileScopeCiSnapshot)
if (($current.Count -ne $runs.Count) -or (($current.Record -join "`n") -cne ($runs.Record -join "`n"))) {
    throw 'CI runs or attempts have changed. No runs were deleted. Run the preview again.'
}

$deleted = 0
try {
    foreach ($run in $targets) {
        $path = "$api/actions/runs/$($run.Id)"
        # Check each run again in case someone started a rerun after confirmation.
        $live = Invoke-FileScopeApi @($path, '--jq', $runFields)
        if ($run.Id -ceq $protectedId -or "$live" -cne $run.Record) {
            throw "CI #$($run.Number) has changed. Run the preview again."
        }
        Write-Host "[$($deleted + 1)/$($targets.Count)] Deleting CI #$($run.Number) (ID $($run.Id))"
        Invoke-FileScopeApi @('--method', 'DELETE', $path, '--silent')
        $deleted++
    }
}
finally {
    Write-Host "$deleted of $($targets.Count) deletion requests succeeded."
}

$remaining = @(Get-FileScopeCiSnapshot)
Write-Host "$repository | Remaining CI runs $($remaining.Count)"
if ($keep.Count -and -not ($remaining | Where-Object { $_.Id -ceq $protectedId })) {
    throw 'Protected CI run #115 is missing after cleanup. Check GitHub.'
}
if ($remaining | Where-Object { $targetIds.ContainsKey($_.Id) }) {
    throw 'Some selected CI runs are still listed. Run the preview again.'
}
if ($remaining.Count -gt $keep.Count) { Write-Warning 'The script left new CI runs untouched.' }
