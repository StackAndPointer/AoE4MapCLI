param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/place-entities.json'
$run = Join-Path $repoRoot ('artifacts/entities-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Arguments) {
    $result = & $exe @Arguments
    if ($LASTEXITCODE) { throw "BridgeHost command $($Arguments[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
if (!$Map) {
    $Map = Join-Path $run 'fixture/smoke.scenario'
    Invoke-Host @('new-fixture', '--with-starts', '--out', $Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$sourceDir = Split-Path -Parent $Map
$out = Join-Path (Join-Path $run 'edited') (Split-Path -Leaf $Map)
function Get-Snapshot {
    Get-ChildItem -LiteralPath $sourceDir -Recurse -File | Get-FileHash | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$before = @(Get-Snapshot)
$validate = Invoke-Host @('plan-validate', '--plan', $plan)
if ($validate.operations -ne 4) { throw 'Incorrect plan validation' }
$catalog = Invoke-Host @('list-entities', '--map', $Map, '--query', 'resource_gold_deposit_small')
if (@($catalog.entities | Where-Object blueprint -ceq 'resource_gold_deposit_small').Count -ne 1) { throw 'Gold deposit missing from catalog' }
$dry = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 4 -or $dry.changes[1].position.x -ne 24.5 -or
    $dry.summary.layers -contains 'resourcenodes' -or (Test-Path -LiteralPath (Split-Path -Parent $out))) { throw 'Unexpected dry run' }
if (Compare-Object $before @(Get-Snapshot)) { throw 'Dry run changed source' }
$applied = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--out', $out)
if (!$applied.ok -or $applied.summary.entityCount -ne ($dry.summary.entityCount + 3)) { throw 'Unexpected applied count' }
$readback = Invoke-Host @('inspect-entities', '--map', $out, '--query', 'resourcenodes')
if ($readback.total -ne 3) { throw 'Unexpected independent readback count' }
foreach ($expected in @(@{id='resource_gold_deposit_small';owner=0;x=24.5;z=-14},
    @{id='resource_pickup_gold';owner=0;x=-11;z=8.5}, @{id='unit_villager_1_eng';owner=1000;x=4;z=24})) {
    $found = @($readback.entities | Where-Object blueprint -ceq $expected.id)
    if ($found.Count -ne 1 -or $found[0].nativePlayerId -ne $expected.owner -or
        [Math]::Abs($found[0].position.x - $expected.x) -gt 0.01 -or
        [Math]::Abs($found[0].position.z - $expected.z) -gt 0.01) { throw "Unexpected entity: $($expected.id)" }
}
if (Compare-Object $before @(Get-Snapshot)) { throw 'Apply changed source' }
[pscustomobject]@{ path=$readback.path; entities=$readback.entities; sourceHashesUnchanged=$true } | ConvertTo-Json -Depth 6
