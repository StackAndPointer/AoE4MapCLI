param([Parameter(Mandatory)][string]$Map)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map=(Resolve-Path -LiteralPath $Map).Path
$run=Join-Path $repoRoot ('artifacts/road-spline-smoke-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$out=Join-Path $run ('edited/'+(Split-Path -Leaf $Map))
$plan=Join-Path $repoRoot 'samples/plans/road-spline.json'
$material='civilizations/dirt/road_4m_dirt_cart_a'
function Invoke-Cli([string[]]$ArgsForCli) {
    $log=Join-Path $run ('bridge-'+[guid]::NewGuid()+'.log')
    $raw=& $exe @ArgsForCli 2>$log
    if($LASTEXITCODE){throw "BridgeHost $($ArgsForCli[0]) exited $LASTEXITCODE; see $log"}
    $raw|ConvertFrom-Json
}
function Snapshot {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path+' '+$_.Hash }
}
$hash=@(Snapshot)
$catalog=Invoke-Cli @('list-strip-materials','--map',$Map,'--query','road_4m_dirt_cart_a')
if($catalog.materials -cnotcontains $material){throw 'Missing installed road strip material'}
$dry=Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if(!$dry.dryRun -or $dry.changes.Count -ne 2 -or $dry.changes[1].material -cne $material -or
    $dry.changes[1].points.Count -ne 4 -or (Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $hash @(Snapshot))){throw 'Invalid road dry-run'}
Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--out',$out)|Out-Null
$actual=Invoke-Cli @('inspect-road-splines','--map',$out,'--query','North track')
$road=$actual.roads[0]
if($actual.total -ne 1 -or $road.name -cne 'North track' -or $road.layer -cne 'native_roads' -or $road.material -cne $material -or
    $road.width -ne 4 -or $road.positionSplineMode -cne 'Linear' -or $road.optimumMaterialWidth -le 0 -or
    ($road.points|ConvertTo-Json -Compress) -cne ($dry.changes[1].points|ConvertTo-Json -Compress)){throw 'Native road readback differs'}
$invalid=Join-Path $run 'missing-material.json'
$bad=Get-Content -Raw -LiteralPath $plan|ConvertFrom-Json
$bad.operations[1].material='civilizations/dirt/nonexistent_test_material'
$bad|ConvertTo-Json -Depth 8|Set-Content -Encoding utf8 -LiteralPath $invalid
$badLog=Join-Path $run 'missing-material.log'
& $exe apply --map $Map --plan $invalid --dry-run 2>$badLog|Out-Null
if($LASTEXITCODE -ne 1 -or (Get-Content -Raw -LiteralPath $badLog) -notmatch 'Installed strip material not found'){throw 'Missing material was not rejected'}
if(Compare-Object $hash @(Snapshot)){throw 'Source bundle changed'}
[pscustomobject]@{path=$out;road=$road;missingMaterialRejected=$true;sourceHashesUnchanged=$true;gameplayTested=$false}|ConvertTo-Json -Depth 7
