param([Parameter(Mandatory)][string]$Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/entity-edit-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$out = Join-Path $run ('edited/' + (Split-Path -Leaf $Map))
function Invoke-Cli([string[]]$Command) {
    $log = Join-Path $run ('bridge-' + [Guid]::NewGuid() + '.log')
    $raw = & $exe @Command 2> $log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $raw | ConvertFrom-Json
}
function Snapshot {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Write-Plan([string]$Label,[array]$Ops) {
    $file = Join-Path $run "$Label.json"
    @{schemaVersion=1;operations=$Ops} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $file -Encoding utf8
    $file
}
$gold = @{blueprint='resource_gold_deposit_small';layer='resourcenodes';owner=0;x=24.5;z=-14}
$coin = @{blueprint='resource_pickup_gold';layer='resourcenodes';owner=0;x=-11;z=8.5}
$villager = @{blueprint='unit_villager_1_eng';layer='resourcenodes';owner=1;x=4;z=24}
$initial = @(Snapshot)
$initialResources = Invoke-Cli @('inspect-entities','--map',$Map,'--query','resourcenodes')
if ($initialResources.total -ne 3) { throw 'Expected three baseline entities' }
$ops = @(@{op='editEntity';target=$gold;x=21;z=-16;yawDegrees=90}, @{op='deleteEntity';target=$coin},
    @{op='addLayer';name='count_nodes'})
$ops += @(for ($i=0; $i -lt 105; $i++) {
    @{op='placeEntity';blueprint='resource_pickup_gold';layer='count_nodes';owner=0;x=(-40+3*($i%15));z=(-34+3*[int][Math]::Floor($i/15))}
})
$plan = Write-Plan 'changes' $ops
$validate = Invoke-Cli @('plan-validate','--plan',$plan)
$preview = Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$preview.dryRun -or $validate.operations -ne 108 -or $preview.changes.Count -ne 108 -or
    $preview.changes[0].before.x -ne 24.5 -or $preview.changes[0].after.x -ne 21 -or
    $preview.changes[1].op -ne 'deleteEntity' -or $preview.changes[1].after -ne $null -or
    (Compare-Object $initial @(Snapshot)) -or (Test-Path -LiteralPath (Split-Path -Parent $out))) { throw 'Unexpected entity preview' }
Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$after = Invoke-Cli @('inspect-entities','--map',$out,'--query','resourcenodes')
$mines = @($after.entities | Where-Object blueprint -eq $gold.blueprint)
$vi = @($after.entities | Where-Object blueprint -eq $villager.blueprint)
$originalVillager = @($initialResources.entities | Where-Object blueprint -eq $villager.blueprint)[0]
if ($after.total -ne 2 -or $mines.Count -ne 1 -or $vi.Count -ne 1 -or $mines[0].position.x -ne 21 -or
    $mines[0].position.z -ne -16 -or $mines[0].nativePlayerId -ne 0 -or
    (@($after.entities | Where-Object blueprint -eq $coin.blueprint).Count -ne 0) -or
    (($originalVillager | ConvertTo-Json -Compress -Depth 6) -cne ($vi[0] | ConvertTo-Json -Compress -Depth 6))) { throw 'Entity readback mismatch' }
$m = $mines[0].orientation
if ($m.Count -ne 9 -or [Math]::Abs($m[0]) -gt .001 -or [Math]::Abs($m[8]) -gt .001 -or
    [Math]::Abs($m[4]-1) -gt .001 -or [Math]::Abs([Math]::Abs($m[2])-1) -gt .001 -or [Math]::Abs($m[2]+$m[6]) -gt .001) {
    throw 'Expected native 90 degree Y-axis orientation' }
$raised = Join-Path $run ('raised/' + (Split-Path -Leaf $Map))
$raisedTarget = @{blueprint=$gold.blueprint;layer=$gold.layer;owner=0;x=21;z=-16}
$heightPlan = Write-Plan 'elevation' @(@{op='editEntity';target=$raisedTarget;y=22.25})
$editedHash = @(Get-ChildItem -LiteralPath (Split-Path -Parent $out) -Recurse -Force -File |
    Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash })
$heightPreview = Invoke-Cli @('apply','--map',$out,'--plan',$heightPlan,'--dry-run')
if (!$heightPreview.dryRun -or $heightPreview.changes[0].before.y -ne $mines[0].position.y -or
    $heightPreview.changes[0].after.y -ne 22.25 -or (Test-Path -LiteralPath (Split-Path -Parent $raised))) { throw 'Unexpected elevation preview' }
Invoke-Cli @('apply','--map',$out,'--plan',$heightPlan,'--out',$raised) | Out-Null
$height = Invoke-Cli @('inspect-entities','--map',$raised,'--query',$gold.blueprint)
if ($height.total -ne 1 -or $height.entities[0].position.y -ne 22.25 -or
    $height.entities[0].position.x -ne 21 -or $height.entities[0].position.z -ne -16 -or
    (($height.entities[0].orientation | ConvertTo-Json -Compress) -cne ($m | ConvertTo-Json -Compress)) -or
    (Compare-Object $editedHash @(Get-ChildItem -LiteralPath (Split-Path -Parent $out) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }))) { throw 'Elevation or input hash readback mismatch' }
$counts = Invoke-Cli @('inspect-entities','--map',$out,'--query','count_nodes')
if ($counts.total -ne 105 -or $counts.entities.Count -ne 100 -or $counts.countsByBlueprint.Count -ne 1 -or
    $counts.countsByBlueprint[0].blueprint -ne $coin.blueprint -or $counts.countsByBlueprint[0].count -ne 105) { throw 'Counts must include unlisted entities' }
foreach ($bad in @(
    @{label='missing';ops=@(@{op='deleteEntity';target=@{blueprint=$gold.blueprint;layer=$gold.layer;owner=1;x=$gold.x;z=$gold.z}});expected='Entity target not found'},
    @{label='duplicate';ops=@(@{op='editEntity';target=$gold;yawDegrees=45},@{op='deleteEntity';target=$gold});expected='Multiple operations target the same entity'},
    @{label='partial-move';ops=@(@{op='editEntity';target=$gold;x=18});expected='Invalid editEntity'},
    @{label='bad-elevation';ops=@(@{op='editEntity';target=$gold;y=1000001});expected='Invalid entity elevation'},
    @{label='delete-elevation';ops=@(@{op='deleteEntity';target=$gold;y=10});expected='Invalid deleteEntity'})) {
    $invalid = Write-Plan $bad.label $bad.ops
    $err = Join-Path $run ($bad.label + '.log')
    & $exe apply --map $Map --plan $invalid --dry-run 2> $err | Out-Null
    if ($LASTEXITCODE -ne 1 -or (Get-Content -Raw -LiteralPath $err) -notmatch $bad.expected) { throw "Expected rejection: $($bad.label)" }
}
if (Compare-Object $initial @(Snapshot)) { throw 'Source bundle changed' }
[pscustomobject]@{path=$out;movedMine=$mines[0];deletedCoin=$true;unchangedVillager=$true;displayed=$counts.entities.Count;
    groupedNodeCount=$counts.countsByBlueprint[0].count;raisedMine=$height.entities[0];rejectedCases=5;sourceHashesUnchanged=$true} | ConvertTo-Json -Depth 7
