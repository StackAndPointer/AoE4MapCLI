param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan=Join-Path $repoRoot 'samples/plans/set-teams.json'
$source=(Resolve-Path -LiteralPath $Map).Path
$sourceDir=Split-Path -Parent $source
$run=Join-Path $repoRoot ('artifacts/team-smoke-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot($dir){Get-ChildItem -LiteralPath $dir -Recurse -File | Sort-Object FullName | ForEach-Object {$_.FullName+' '+(Get-FileHash -LiteralPath $_.FullName).Hash}}
$before=@(Snapshot $sourceDir)
$dry=& $exe apply --map $source --plan $plan --dry-run | ConvertFrom-Json
if($LASTEXITCODE){throw 'dry-run failed'}
if(!$dry.dryRun -or $dry.changes.Count -ne 2){throw 'unexpected dry-run result'}
$afterDry=@(Snapshot $sourceDir)
if(Compare-Object $before $afterDry){throw 'dry-run changed source'}
$out=Join-Path $run 'map/smoke.scenario'
$result=& $exe apply --map $source --plan $plan --out $out | ConvertFrom-Json
if($LASTEXITCODE){throw 'apply failed'}
$afterApply=@(Snapshot $sourceDir)
if(Compare-Object $before $afterApply){throw 'apply changed source'}
if($result.summary.players[0].teamId -ne 1 -or $result.summary.players[1].teamId -ne 1){throw 'teams did not persist'}
$reopened=& $exe inspect --map $out | ConvertFrom-Json
if($reopened.players[0].teamId -ne 1 -or $reopened.players[1].teamId -ne 1){throw 'reopen verification failed'}
$result | ConvertTo-Json -Depth 10
