param([Parameter(Mandatory)][string]$Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/layer-batch-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$name = Split-Path -Leaf $Map
function Invoke-Cli([string[]]$Command) {
    $log = Join-Path $run ('bridge-' + [Guid]::NewGuid() + '.log')
    $raw = & $exe @Command 2> $log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $raw | ConvertFrom-Json
}
function Snapshot([string]$InputMap) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $InputMap) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Write-Plan([string]$Label,[array]$Ops) {
    $file = Join-Path $run "$Label.json"
    @{schemaVersion=1;operations=$Ops} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $file -Encoding utf8
    $file
}
function Stage([string]$InputMap,[string]$Label,[array]$Ops) {
    $out = Join-Path $run "$Label/$name"
    $plan = Write-Plan $Label $Ops
    $hash = @(Snapshot $InputMap)
    $dry = Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--dry-run')
    if (!$dry.dryRun -or $dry.changes.Count -ne $Ops.Count -or (Compare-Object $hash @(Snapshot $InputMap)) -or
        (Test-Path -LiteralPath (Split-Path -Parent $out))) { throw "Unexpected preview: $Label" }
    foreach ($c in $dry.changes | Where-Object op -eq 'deleteLayer') {
        if ($c.name -eq 'draft_c' -and $c.entitiesRemoved -ne 1) { throw 'Preview did not report the deleted node' }
    }
    Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--out',$out) | Out-Null
    if (Compare-Object $hash @(Snapshot $InputMap)) { throw "Source changed: $Label" }
    $out
}
$hash = @(Snapshot $Map)
$seed = Stage $Map 'seeded' @(
    @{op='addLayer';name='draft_b'},@{op='addLayer';name='draft_c'},@{op='addLayer';name='draft_d'},@{op='addLayer';name='untouched'},
    @{op='placeEntity';blueprint='resource_pickup_gold';layer='draft_b';owner=0;x=-12;z=12},
    @{op='placeEntity';blueprint='resource_pickup_gold';layer='draft_c';owner=0;x=-18;z=12})
$before = Invoke-Cli @('inspect','--map',$seed)
$defaultName = @($before.layerDetails | Where-Object isDefault)[0].name
if (!$defaultName -or @($before.playerStarts).Count -ne 2 -or $before.layers -notcontains 'resourcenodes') { throw 'Unexpected seed' }
$oldGold = Invoke-Cli @('inspect-entities','--map',$seed,'--query','resource_gold_deposit_small')
$out = Stage $seed 'batched' @(
    @{op='renameLayer';from='RESOURCENODES';to='resources_saved'},@{op='deleteLayer';name='draft_c'},
    @{op='renameLayer';from='draft_b';to='draft_b_final'},@{op='deleteLayer';name='draft_d'},
    @{op='addLayer';name='added'},@{op='placeEntity';blueprint='resource_pickup_gold';layer='added';owner=0;x=13;z=-17})
$summary = Invoke-Cli @('inspect','--map',$out)
foreach ($want in $defaultName,'resources_saved','draft_b_final','untouched','added') {
    if ($summary.layers -cnotcontains $want) { throw "Layer not saved: $want" }
}
foreach ($gone in 'resourcenodes','draft_b','draft_c','draft_d') {
    if ($summary.layers -contains $gone) { throw "Old layer still present: $gone" }
}
if ($summary.entityCount -ne $before.entityCount -or (Compare-Object ($before.playerStarts | ConvertTo-Json -Depth 6) ($summary.playerStarts | ConvertTo-Json -Depth 6))) {
    throw 'Unexpected global entity count or changed player starts'
}
$layerDir = Join-Path (Split-Path -Parent $out) ([IO.Path]::GetFileNameWithoutExtension($name))
foreach ($want in 'resources_saved','draft_b_final','untouched','added') {
    if (!(Test-Path -LiteralPath (Join-Path $layerDir ($want + '.layer')) -PathType Leaf)) { throw "Missing .layer file: $want" }
}
foreach ($gone in 'resourcenodes','draft_b','draft_c','draft_d') {
    foreach ($ext in '.layer','.exclude') {
        if (Test-Path -LiteralPath (Join-Path $layerDir ($gone + $ext))) { throw "Stale sidecar: $gone$ext" }
    }
}
$newGold = Invoke-Cli @('inspect-entities','--map',$out,'--query','resource_gold_deposit_small')
if ($newGold.total -ne 1 -or $newGold.entities[0].layer -cne 'resources_saved' -or
    ($oldGold.entities[0].position | ConvertTo-Json -Compress) -cne ($newGold.entities[0].position | ConvertTo-Json -Compress)) { throw 'Renamed layer lost its entity' }
$coins = Invoke-Cli @('inspect-entities','--map',$out,'--query','resource_pickup_gold')
if (@($coins.entities | Where-Object {$_.layer -eq 'draft_b_final' -and $_.position.x -eq -12}).Count -ne 1 -or
    @($coins.entities | Where-Object {$_.position.x -eq -18 -and $_.position.z -eq 12}).Count -ne 0 -or
    @($coins.entities | Where-Object {$_.layer -eq 'added' -and $_.position.x -eq 13}).Count -ne 1) { throw 'Batch coin persistence mismatch' }
$seedHash = @(Snapshot $seed)
foreach ($bad in @(
    @{label='default';ops=@(@{op='deleteLayer';name=$defaultName});expected='default layer cannot be renamed or deleted'},
    @{label='chain';ops=@(@{op='renameLayer';from='resourcenodes';to='alpha'},@{op='renameLayer';from='alpha';to='beta'});expected='Conflicting layer operation'},
    @{label='entity-on-destination';ops=@(@{op='renameLayer';from='resourcenodes';to='alpha'},@{op='placeEntity';blueprint='resource_pickup_gold';layer='alpha';owner=0;x=13;z=3});expected='touches a layer being renamed or deleted'},
    @{label='occupied';ops=@(@{op='renameLayer';from='resourcenodes';to='draft_c'});expected='Layer already exists'})) {
    $plan = Write-Plan $bad.label $bad.ops
    $err = Join-Path $run ($bad.label + '.log')
    & $exe apply --map $seed --plan $plan --dry-run 2> $err | Out-Null
    if ($LASTEXITCODE -ne 1 -or (Get-Content -Raw -LiteralPath $err) -notmatch $bad.expected) { throw "Expected rejection: $($bad.label); see $err" }
}
if ((Compare-Object $seedHash @(Snapshot $seed)) -or (Compare-Object $hash @(Snapshot $Map))) { throw 'Source was modified' }
[pscustomobject]@{path=$out;renamed=2;deleted=2;added=1;verifiedContents=$true;rejectedCases=4;sourceHashesUnchanged=$true} | ConvertTo-Json
