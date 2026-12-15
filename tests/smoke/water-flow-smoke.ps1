param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/water-flow-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Invoke-FlowHost([string[]] $Command) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $result = & $exe @Command 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $result | ConvertFrom-Json
}
function Snapshot([string] $Path) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Path) -Recurse -File -Force | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$sourceHash = @(Snapshot $Map)
$plan = Join-Path $repoRoot 'samples/plans/paint-water-flow.json'
$file = Split-Path -Leaf $Map
$plus = Join-Path $run "plus/$file"
$minus = Join-Path $run "minus/$file"
$coords = '--at=0,24;1,25;2,24;0,22;0,-24'
$base = Invoke-FlowHost @('inspect-water-flow','--map',$Map,$coords)
$preview = Invoke-FlowHost @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$preview.dryRun -or $preview.changes[0].after.directionDegrees -ne 90 -or $preview.changes[0].after.strength -ne .75 -or
    $preview.changes[0].unchangedBoundaryCells -ne 16 -or (Test-Path -LiteralPath (Split-Path -Parent $plus)) -or
    (Compare-Object $sourceHash @(Snapshot $Map))) { throw 'Invalid water-flow preview' }
Invoke-FlowHost @('apply','--map',$Map,'--plan',$plan,'--out',$plus) | Out-Null
$positive = Invoke-FlowHost @('inspect-water-flow','--map',$plus,$coords)
function Rgb($p) { "$($p.r),$($p.g),$($p.b)" }
if ((Rgb $base.samples[0]) -ne '128,128,0' -or $positive.samples[0].r -lt 221 -or $positive.samples[0].r -gt 225 -or
    [Math]::Abs($positive.samples[0].g - 128) -gt 1 -or (Rgb $positive.samples[1]) -ne (Rgb $positive.samples[0])) {
    throw '90 degree native color or square coverage changed'
}
$counter = Join-Path $run 'reverse.json'
@{schemaVersion=1;operations=@(@{op='paintWaterFlow';x=0;z=24;size=3;strength=.75;directionDegrees=270})} |
    ConvertTo-Json -Depth 6 | Set-Content -Encoding utf8 -LiteralPath $counter
$plusHash = @(Snapshot $plus)
Invoke-FlowHost @('apply','--map',$plus,'--plan',$counter,'--out',$minus) | Out-Null
$negative = Invoke-FlowHost @('inspect-water-flow','--map',$minus,$coords)
if ($negative.samples[0].r -lt 30 -or $negative.samples[0].r -gt 34 -or [Math]::Abs($negative.samples[0].g - 128) -gt 1 -or
    (Rgb $negative.samples[1]) -ne (Rgb $negative.samples[0])) { throw '270 degree native color or square coverage changed' }
foreach ($i in 2..4) {
    if ((Rgb $positive.samples[$i]) -ne (Rgb $base.samples[$i]) -or (Rgb $negative.samples[$i]) -ne (Rgb $base.samples[$i])) {
        throw "Unpainted test cell $i changed"
    }
}
if ($positive.renderingVerified -ne $false -or $negative.renderingVerified -ne $false -or
    (Compare-Object $sourceHash @(Snapshot $Map)) -or (Compare-Object $plusHash @(Snapshot $plus))) { throw 'Input changed or invalid rendering evidence' }
[pscustomobject]@{path=$minus;baseline=(Rgb $base.samples[0]);direction90=(Rgb $positive.samples[0]);direction270=(Rgb $negative.samples[0]);
    boundaryAndFarCellUnchanged=$true;sourceHashesUnchanged=$true;renderingVerified=$false} | ConvertTo-Json
