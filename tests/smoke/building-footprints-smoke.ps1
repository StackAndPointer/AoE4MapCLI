param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$source = Split-Path -Parent $Map
$run = Join-Path $repoRoot ('artifacts/building-footprints-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Invoke-Cli([string[]] $Arguments) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $raw = & $exe @Arguments 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Arguments[0]) exited $LASTEXITCODE; see $log" }
    $raw | ConvertFrom-Json
}
function Snapshot([string] $Directory) {
    Get-ChildItem -LiteralPath $Directory -Recurse -File -Force | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Audit([string] $Path) {
    $result = Invoke-Cli @('inspect-building-footprints','--map',$Path,'--query','buildings')
    if (!$result.ok -or $result.matched -ne 3 -or $result.measured -ne 3 -or $result.unmeasured -ne 0 -or
        $result.pairCount -ne 3 -or $result.pairsTruncated -or $result.gameplayVerified -ne $false) { throw 'Invalid footprint audit coverage' }
    $result
}
function Assert-Near([double] $Actual, [double] $Expected, [string] $Label) {
    if ([Math]::Abs($Actual - $Expected) -gt 0.002) { throw "$Actual for $Label; expected $Expected" }
}
$original = @(Snapshot $source)
$before = Audit $Map
$town = $before.footprints | Where-Object blueprint -ceq 'building_town_center_eng'
$house = $before.footprints | Where-Object blueprint -ceq 'building_house_control_eng'
$wall = $before.footprints | Where-Object blueprint -ceq 'building_stone_wall_jin'
Assert-Near $town.sizeX 12 'town center X'
Assert-Near $house.sizeX 4 'house X'
Assert-Near $wall.sizeX 6 'wall default X'
Assert-Near $wall.sizeZ 4 'wall default Z'
if ($before.overlapPairs -ne 0 -or $before.touchingPairs -ne 1 -or $before.minimumClearance -ne 0) {
    throw 'Original town center and house should touch without overlapping'
}
$plan = Join-Path $run 'overlap-and-rotation.json'
@{schemaVersion=1;operations=@(
    @{op='editEntity';target=@{blueprint=$house.blueprint;layer=$house.layer;owner=1;x=$house.x;z=$house.z};x=26;z=22},
    @{op='editEntity';target=@{blueprint=$wall.blueprint;layer=$wall.layer;owner=0;x=$wall.x;z=$wall.z};yawDegrees=90}
)} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $plan -Encoding utf8
$out = Join-Path $run ('overlap/' + (Split-Path -Leaf $Map))
$dry = Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes[0].after.x -ne 26 -or $dry.changes[1].yawDegrees -ne 90 -or
    (Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $original @(Snapshot $source))) { throw 'Invalid footprint fixture preview' }
Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$after = Audit $out
$rotated = $after.footprints | Where-Object blueprint -ceq $wall.blueprint
Assert-Near $rotated.sizeX 4 'rotated wall X'
Assert-Near $rotated.sizeZ 6 'rotated wall Z'
if ($after.overlapPairs -ne 1 -or $after.touchingPairs -ne 0 -or $after.minimumClearance -ne 0 -or !$after.pairs[0].overlap -or
    (@($after.pairs[0].first.blueprint,$after.pairs[0].second.blueprint) -cnotcontains $house.blueprint)) { throw 'Expected a town center/house overlap' }
$next = Join-Path $run 'separate.json'
@{schemaVersion=1;operations=@(@{op='editEntity';target=@{blueprint=$house.blueprint;layer=$house.layer;owner=1;x=26;z=22};x=33;z=22})} |
    ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $next -Encoding utf8
$separated = Join-Path $run ('clear/' + (Split-Path -Leaf $Map))
$overlapHashes = @(Snapshot (Split-Path -Parent $out))
Invoke-Cli @('apply','--map',$out,'--plan',$next,'--out',$separated) | Out-Null
$final = Audit $separated
Assert-Near $final.minimumClearance 3 'positive horizontal clearance'
if ($final.overlapPairs -ne 0 -or $final.touchingPairs -ne 0 -or (Compare-Object $original @(Snapshot $source)) -or
    (Compare-Object $overlapHashes @(Snapshot (Split-Path -Parent $out)))) { throw 'Unclear layout or input bundle changed' }
[pscustomobject]@{path=$separated;wallBefore=@($wall.sizeX,$wall.sizeZ);wallAfter=@($rotated.sizeX,$rotated.sizeZ);
    initialTouchingPairs=$before.touchingPairs;testOverlapPairs=$after.overlapPairs;finalClearance=$final.minimumClearance;
    sourceHashesUnchanged=$true;gameplayVerified=$false} | ConvertTo-Json -Depth 6
