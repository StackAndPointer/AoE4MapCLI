param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plans = Join-Path $repoRoot 'samples/plans'
$plan = Join-Path $plans 'paint-riverbank.json'
$run = Join-Path $repoRoot ('artifacts/land-tiles-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) {
    $result = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
if (!$Map) {
    $fixture = Join-Path $run 'fixture/smoke.scenario'
    $Map = Join-Path $run 'river/smoke.scenario'
    Invoke-Host @('new-fixture','--with-starts','--out',$fixture) | Out-Null
    Invoke-Host @('apply','--map',$fixture,'--plan',(Join-Path $plans 'river-and-ford.json'),'--out',$Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$source = Split-Path -Parent $Map
$out = Join-Path (Join-Path $run 'painted') (Split-Path -Leaf $Map)
function Get-Snapshot {
    Get-ChildItem -LiteralPath $source -Recurse -File -Force | Sort-Object FullName |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$sourceHashes = @(Get-Snapshot)
$catalog = Invoke-Host @('list-land-tiles','--map',$Map,'--query','sand_pebble_beach_a')
$expected = (Get-Content -LiteralPath $plan -Raw | ConvertFrom-Json).operations[0].material.Replace('/', [char]92)
if (@($catalog.materials | Where-Object material -ceq $expected).Count -ne 1) { throw 'Expected one official tile ID' }
$format = Invoke-Host @('plan-validate','--plan',$plan)
if ($format.operations -ne 1) { throw 'Unexpected operation count' }
$controlBefore = Invoke-Host @('inspect-land-tile','--map',$Map,'--at=26,0')
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
$change = $dry.changes[0]
if (!$dry.dryRun -or $change.op -ne 'paintLandTile' -or $change.material -cne $expected -or $change.size -ne 3 -or
    !$change.addsMaterial -or $change.previousCenterMaterial -ceq $expected -or (Test-Path -LiteralPath (Split-Path -Parent $out)) -or
    (Compare-Object $sourceHashes @(Get-Snapshot))) { throw 'Preview metadata or source state is wrong' }
Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$center = Invoke-Host @('inspect-land-tile','--map',$out,'--at=18,0')
$controlAfter = Invoke-Host @('inspect-land-tile','--map',$out,'--at=26,0')
if ($center.material -cne $expected -or $center.cellX -ne $change.cellX -or $center.cellY -ne $change.cellY) { throw 'Center material did not persist' }
if ($controlBefore.material -cne $controlAfter.material) { throw 'Control point changed outside brush' }
if (Compare-Object $sourceHashes @(Get-Snapshot)) { throw 'Apply changed the source bundle' }
[pscustomobject]@{ path=$out; material=$center.material; cellX=$center.cellX; cellY=$center.cellY;
    outsideControlMaterial=$controlAfter.material; outsideControlUnchanged=$true; sourceHashesUnchanged=$true } | ConvertTo-Json
