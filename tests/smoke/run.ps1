param(
    [switch] $All,
    [ValidateRange(1, 16)][int] $Jobs = 1
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')

$logRoot = Join-Path $repoRoot ('artifacts/smoke-run-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $logRoot | Out-Null
$timer = [Diagnostics.Stopwatch]::StartNew()
$cases = [ordered]@{}
function Add-Smoke([string] $Name, [string] $InputFrom, [string] $InputParameter = 'Map') {
    $cases[$Name] = [pscustomobject]@{
        Name = $Name; Script = Join-Path $PSScriptRoot "$Name.ps1"; Status = 'Pending'
        InputFrom = $InputFrom; InputParameter = $InputParameter; Path = $null
        Log = Join-Path $logRoot "$Name.stderr.log"
    }
}
Add-Smoke 'skill-recipes-smoke'
Add-Smoke 'camera-path-smoke'
Add-Smoke 'smoke'
if ($All) {
    Add-Smoke 'river-smoke'
    Add-Smoke 'entities-smoke'
    Add-Smoke 'starts-smoke'
    Add-Smoke 'start-lifecycle-smoke' 'starts-smoke'
    Add-Smoke 'layer-start-protection-smoke' 'start-lifecycle-smoke'
    Add-Smoke 'buildings-smoke'
    Add-Smoke 'building-footprints-smoke' 'buildings-smoke'
    Add-Smoke 'lake-smoke'
    Add-Smoke 'rectangular-smoke'
    Add-Smoke 'wizard-smoke'
    Add-Smoke 'scenario-type-smoke'
    foreach ($name in 'team-smoke', 'heightmap-smoke', 'heightmap16-smoke') {
        Add-Smoke $name 'smoke'
    }
    Add-Smoke 'layer-ops-smoke' 'entities-smoke'
    Add-Smoke 'layer-batch-smoke' 'entities-smoke'
    Add-Smoke 'layer-metadata-smoke' 'entities-smoke'
    Add-Smoke 'entity-edit-smoke' 'entities-smoke'
    Add-Smoke 'road-spline-smoke' 'entities-smoke'
    Add-Smoke 'wall-spline-smoke' 'smoke'
    Add-Smoke 'sculpt-smoke' 'smoke'
    Add-Smoke 'overlap-brushes-smoke' 'smoke'
    Add-Smoke 'canvas-smoke' 'sculpt-smoke'
    Add-Smoke 'objects-smoke' 'canvas-smoke'
    Add-Smoke 'editor-settings-smoke' 'objects-smoke'
    Add-Smoke 'painter-smoke' 'editor-settings-smoke'
    Add-Smoke 'canvas-transfer-smoke' 'painter-smoke'
    Add-Smoke 'path-edits-smoke' 'smoke'
    Add-Smoke 'entity-properties-smoke' 'smoke'
    Add-Smoke 'route-connectivity-smoke' 'entities-smoke'
    Add-Smoke 'relative-height-smoke' 'river-smoke'
    Add-Smoke 'relative-water-height-smoke' 'river-smoke'
    Add-Smoke 'relative-water-height16-smoke' 'river-smoke'
    Add-Smoke 'water-flow-smoke' 'river-smoke'
    Add-Smoke 'minimap-render-smoke' 'river-smoke'
    Add-Smoke 'screenshot-smoke' 'river-smoke'
    if ((Get-Command ffmpeg.exe -ErrorAction SilentlyContinue) -and (Get-Command ffprobe.exe -ErrorAction SilentlyContinue)) {
        Add-Smoke 'record-smoke' 'river-smoke'
    }
    foreach ($name in 'terrain-area-smoke', 'impass-smoke', 'land-tiles-smoke', 'road-surface-smoke', 'ford-route-smoke') {
        Add-Smoke $name 'river-smoke'
    }
    Add-Smoke 'ford-e2e-smoke' 'river-smoke' 'RiverMap'
}

# Run each case in its own PowerShell process when Jobs > 1. The Bridge already
# runs in a separate process per CLI call; do not load it into a shared runspace.
$worker = {
    param([string] $Script, [hashtable] $Parameters, [string] $Game, [string] $Log)
    $ErrorActionPreference = 'Stop'
    Push-Location -LiteralPath $Game
    try {
        $raw = (& $Script @Parameters 2> $Log) -join [Environment]::NewLine
        if ([string]::IsNullOrWhiteSpace($raw)) { throw 'Smoke script did not return JSON.' }
        $result = ConvertFrom-Json -InputObject $raw
        if ($null -eq $result) { throw 'Smoke script returned an empty result.' }
        [pscustomobject]@{ SmokeOutcome = $true; Passed = $true; Json = $raw; Path = $result.path; Error = $null }
    } catch {
        [pscustomobject]@{ SmokeOutcome = $true; Passed = $false; Json = $null; Path = $null; Error = ($_ | Out-String).Trim() }
    } finally {
        Pop-Location
    }
}

function Complete-Smoke($Case, $Outcome, [string] $JobError) {
    if ($Outcome -and $Outcome.Passed) {
        if ($outputsNeeded -contains $Case.Name -and
            (!$Outcome.Path -or !(Test-Path -LiteralPath $Outcome.Path -PathType Leaf))) {
            $JobError = 'Dependency producer did not return an existing scenario path.'
        } else {
            $Case.Status = 'Passed'
            $Case.Path = $Outcome.Path
            Write-Host "PASS $($Case.Name)"
            Write-Host $Outcome.Json
            return
        }
    }
    $Case.Status = 'Failed'
    $reason = if ($JobError) { $JobError } elseif ($Outcome) { $Outcome.Error } else { 'Worker returned no result.' }
    Write-Host "FAIL $($Case.Name): $reason"
    if (Test-Path -LiteralPath $Case.Log) { Write-Host "  stderr: $($Case.Log)" }
}

$outputsNeeded = @($cases.Values | ForEach-Object InputFrom | Where-Object { $_ })
$running = @{}
Write-Host "Smoke: $($cases.Count) cases, max $Jobs concurrent; logs: $logRoot"
try {
    while ($true) {
        foreach ($case in $cases.Values) {
            if ($case.Status -ne 'Pending') { continue }
            if ($case.InputFrom -and $cases[$case.InputFrom].Status -in 'Failed', 'Skipped') {
                $case.Status = 'Skipped'
                Write-Host "SKIP $($case.Name): $($case.InputFrom) did not pass."
                continue
            }
            if ($running.Count -ge $Jobs) { continue }
            if ($case.InputFrom -and $cases[$case.InputFrom].Status -ne 'Passed') { continue }
            $parameters = @{}
            if ($case.InputFrom) { $parameters[$case.InputParameter] = $cases[$case.InputFrom].Path }
            $case.Status = 'Running'
            Write-Host "RUN  $($case.Name)"
            if ($Jobs -eq 1) {
                Complete-Smoke $case (& $worker $case.Script $parameters $game $case.Log)
            } else {
                $job = Start-Job -Name $case.Name -ScriptBlock $worker -ArgumentList $case.Script, $parameters, $game, $case.Log
                $running[$job.Id] = @{ Job = $job; Case = $case }
            }
        }
        if ($running.Count) {
            $finished = Wait-Job -Any -Job @($running.Values | ForEach-Object Job)
            $entry = $running[$finished.Id]
            $workerErrors = @()
            $outcome = Receive-Job -Job $finished -ErrorAction SilentlyContinue -ErrorVariable workerErrors |
                Where-Object { $_.SmokeOutcome } | Select-Object -Last 1
            $jobError = if ($finished.State -ne 'Completed') {
                "$($finished.State): $($workerErrors -join '; ') $($finished.ChildJobs[0].JobStateInfo.Reason)"
            }
            Remove-Job -Job $finished
            $running.Remove($finished.Id)
            Complete-Smoke $entry.Case $outcome $jobError
        } elseif ($cases.Values.Status -notcontains 'Pending') {
            break
        } else {
            # All dependencies are declared before their consumers.
            throw 'Smoke dependency graph contains an unresolved case.'
        }
    }
} finally {
    foreach ($entry in $running.Values) {
        Remove-Job -Job $entry.Job -Force -ErrorAction SilentlyContinue
    }
}

$passed = @($cases.Values | Where-Object Status -eq 'Passed').Count
$failed = @($cases.Values | Where-Object Status -eq 'Failed').Count
$skipped = @($cases.Values | Where-Object Status -eq 'Skipped').Count
Write-Host ('Smoke: {0} passed, {1} failed, {2} skipped in {3:N1}s' -f $passed, $failed, $skipped, $timer.Elapsed.TotalSeconds)
if ($failed -or $skipped) { throw "Smoke suite failed. See $logRoot" }
