param([Parameter(Mandatory)][string] $RiverMap)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plans=Join-Path $repoRoot 'samples/plans'
$run=Join-Path $repoRoot ('artifacts/ford-e2e-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force|Out-Null
function Invoke-Host([string[]]$Command){$result=& $exe @Command;if($LASTEXITCODE){throw "BridgeHost $($Command[0]) exited $LASTEXITCODE"};$result|ConvertFrom-Json}
function Snapshot([string]$dir){Get-ChildItem -LiteralPath $dir -Recurse -File -Force|Sort-Object FullName|Get-FileHash -Algorithm SHA256|ForEach-Object{$_.Path+' '+$_.Hash}}
$RiverMap=(Resolve-Path -LiteralPath $RiverMap).Path
$source=Split-Path -Parent $RiverMap
$original=@(Snapshot $source)
$bankPlan=Join-Path $plans 'paint-riverbank.json'
$roadPlan=Join-Path $plans 'paint-ford-road-surface.json'
$pathPlan=Join-Path $plans 'paint-ford-infantry.json'
function Apply-Stage([string]$InputMap,[string]$Name,[string]$Plan){
    $validation=Invoke-Host @('plan-validate','--plan',$Plan)
    if($validation.operations -ne 1){throw "Unexpected operation count in $Plan"}
    $output=Join-Path (Join-Path $run $Name) (Split-Path -Leaf $InputMap)
    $dry=Invoke-Host @('apply','--map',$InputMap,'--plan',$Plan,'--dry-run')
    if(!$dry.dryRun -or (Test-Path -LiteralPath (Split-Path -Parent $output))){throw "Dry-run failed at $Name"}
    if(Compare-Object $original @(Snapshot $source)){throw "Original source changed during $Name dry-run"}
    Invoke-Host @('apply','--map',$InputMap,'--plan',$Plan,'--out',$output)|Out-Null
    return $output
}
$bank=Apply-Stage $RiverMap 'bank' $bankPlan
$paved=Apply-Stage $bank 'paved' $roadPlan
$blocked=Apply-Stage $paved 'blocked' $pathPlan
$routeBlocked=Invoke-Host @('inspect-impass-path','--map',$blocked,'--query','infantry','--at=-18,0;-6,0;6,0;18,0')
if($routeBlocked.blockedCells -ne $routeBlocked.sampledCells -or $routeBlocked.sampledCells -lt 30){throw 'Ford blocking did not persist across the sampled route'}
$clearPlan=Join-Path $plans 'clear-ford-infantry.json'
$ford=Apply-Stage $blocked 'ford' $clearPlan
$land=Invoke-Host @('sample-heights','--map',$ford)
$water=Invoke-Host @('sample-water-heights','--map',$ford)
if($land.samples.Count -ne 25 -or $water.samples.Count -ne 25){throw 'River sample count changed'}
$depth=[double]$water.samples[12].height-[double]$land.samples[12].height
$bankRead=Invoke-Host @('inspect-land-tile','--map',$ford,'--at=18,0')
$roadRead=Invoke-Host @('inspect-land-tile','--map',$ford,'--at=0,0')
$route=Invoke-Host @('inspect-impass-path','--map',$ford,'--query','infantry','--at=-18,0;-6,0;6,0;18,0')
$material='biome_temperate_deciduous\sand\sand_pebble_beach_a'
if($depth -le 0 -or $bankRead.material -cne $material -or $roadRead.material -cne $material -or $route.blockedCells -ne 0 -or $route.sampledCells -lt 30){throw 'End-to-end river/shore/ford surface verification failed'}
if(Compare-Object $original @(Snapshot $source)){throw 'Original input bundle changed'}
[pscustomobject]@{riverMap=$RiverMap;endToEndMap=$ford;shoreMaterial=$bankRead.material;pathSurfaceMaterial=$roadRead.material;centralWaterMinusLand=$depth;
    infantryMask=@{afterBlocked=$routeBlocked.blockedCells;afterClear=$route.blockedCells;sampled=$route.sampledCells};visualRoadObject='not created; path is surface material only';
    sourceHashesUnchanged=$true;editorRendering='not tested';inGamePathfinding='not tested'}|ConvertTo-Json -Depth 5
