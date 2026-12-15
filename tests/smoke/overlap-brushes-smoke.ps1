param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/overlap-brushes.json'
$preview = Invoke-Editor apply --map $Map --plan $plan --dry-run
if ($preview.changes.Count -ne 9 -or $preview.changes[0].unchangedBoundaryCells -ne 13 -or
    $preview.changes[1].unchangedBoundaryCells -ne 13) { throw 'Incorrect shared flow boundary.' }
Invoke-Editor apply --map $Map --plan $plan --out $saved | Out-Null
$flow = (Invoke-Editor inspect-water-flow --map $saved '--at=-1,24;0,24;2,24;3,24').samples
if ($flow.Count -ne 4 -or $flow[0].r -lt 220 -or $flow[1].r -gt 35 -or
    $flow[1].r -ne $flow[2].r -or $flow[3].r -ne 128) { throw 'Flow overlap or boundary mismatch.' }
$path = Invoke-Editor inspect-impass-path --map $saved --query infantry '--at=22,0;26,0'
if ($path.sampledCells -ne 5 -or $path.blockedCells -ne 1 -or !$path.samples[2].blocked) {
    throw 'Impass path did not respect brush order.'
}
$side = Invoke-Editor inspect-impass --map $saved --query infantry '--at=24,1'
if (!$side.blocked) { throw 'Path erased an adjacent cell.' }
CheckSource
@{path=$saved;red=$flow.r;blocked=$path.samples.blocked} | ConvertTo-Json
