param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/sculpt-valley.json'
$bad = (Get-Content -Raw $plan | ConvertFrom-Json).operations[3]
$bad.points = @($bad.points[0])
Reject-Operation $bad
$preview = Invoke-Editor apply --map $Map --plan $plan --dry-run
if ($preview.changes.Count -ne 8 -or $preview.changes[2].maximum -le 16) { throw 'Incorrect overlapping brush preview.' }
CheckSource
Invoke-Editor apply --map $Map --plan $plan --out $saved | Out-Null
$land = (Invoke-Editor sample-heights --map $saved '--at=0,13;-20,20;0,26').samples.height
$water = (Invoke-Editor sample-water-heights --map $saved '--at=-16,-19').samples[0].height
if ([math]::Abs($land[0]-6.5) -gt 0.025 -or $land[1] -le 16 -or [math]::Abs($land[2]-13) -gt 0.025 -or
    [math]::Abs($water-2) -gt 0.025) { throw 'Incorrect ramp, hill or pool.' }
CheckSource
@{path=$saved;land=$land;water=$water} | ConvertTo-Json
