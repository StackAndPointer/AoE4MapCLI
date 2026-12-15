param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan=Join-Path $repoRoot 'samples/plans/place-buildings.json'
$run=Join-Path $repoRoot ('artifacts/buildings-smoke-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $ArgsList){$result=& $exe @ArgsList;if($LASTEXITCODE){throw "BridgeHost $($ArgsList[0]) exited $LASTEXITCODE"};$result|ConvertFrom-Json}
if(!$Map){$Map=Join-Path $run 'fixture/smoke.scenario';Invoke-Host @('new-fixture','--with-starts','--out',$Map)|Out-Null}
$Map=(Resolve-Path -LiteralPath $Map).Path
$source=Split-Path -Parent $Map
$out=Join-Path (Join-Path $run 'buildings') (Split-Path -Leaf $Map)
function Snapshot([string]$dir){Get-ChildItem -LiteralPath $dir -Recurse -File -Force|Sort-Object FullName|Get-FileHash -Algorithm SHA256|ForEach-Object{$_.Path+' '+$_.Hash}}
$hashes=@(Snapshot $source)
$valid=Invoke-Host @('plan-validate','--plan',$plan)
if($valid.operations -ne 4){throw 'Expected layer plus three building placements'}
$queries=@(@{id='building_town_center_eng';q='town_center'},@{id='building_house_control_eng';q='house'},@{id='building_stone_wall_jin';q='stone_wall'})
foreach($entry in $queries){$catalog=Invoke-Host @('list-entities','--map',$Map,'--query',$entry.q);if(@($catalog.entities|Where-Object blueprint -ceq $entry.id).Count -ne 1){throw "Blueprint absent: $($entry.id)"}}
$before=Invoke-Host @('inspect','--map',$Map)
$dry=Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if(!$dry.dryRun -or $dry.changes.Count -ne 4 -or $dry.changes[1].position.x -ne 22 -or $dry.changes[2].position.x -ne 30 -or
   (Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $hashes @(Snapshot $source))){throw 'Invalid building preview or source mutation'}
$apply=Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$out)
if(!$apply.ok -or $apply.summary.entityCount -ne ($before.entityCount+3)){throw 'Unexpected saved building count'}
$read=Invoke-Host @('inspect-entities','--map',$out,'--query','buildings')
if($read.total -ne 3){throw 'Expected three persisted entities'}
$expected=@(@{id='building_town_center_eng';owner=1000;x=22;z=22},@{id='building_house_control_eng';owner=1000;x=30;z=22},@{id='building_stone_wall_jin';owner=0;x=-24;z=-20})
foreach($item in $expected){$entity=@($read.entities|Where-Object blueprint -ceq $item.id);if($entity.Count -ne 1 -or $entity[0].nativePlayerId -ne $item.owner -or [Math]::Abs($entity[0].position.x-$item.x)-gt 0.01 -or [Math]::Abs($entity[0].position.z-$item.z)-gt 0.01){throw "Readback mismatch: $($item.id)"}}
if(Compare-Object $hashes @(Snapshot $source)){throw 'Source bundle changed'}
[pscustomobject]@{path=$out;entities=$read.entities;sourceHashesUnchanged=$true;footprintClearance='not checked by Bridge placement API';orientation='default blueprint orientation';gameplay='not tested'}|ConvertTo-Json -Depth 6
