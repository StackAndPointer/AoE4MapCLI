param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/paint-ford-road-surface.json'
$run = Join-Path $repoRoot ('artifacts/road-surface-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) { $result = & $exe @Command; if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }; $result | ConvertFrom-Json }
$Map = (Resolve-Path -LiteralPath $Map).Path
$sourceDir = Split-Path -Parent $Map
$out = Join-Path (Join-Path $run 'paved') (Split-Path -Leaf $Map)
function Snapshot([string] $dir) { Get-ChildItem -LiteralPath $dir -Recurse -File -Force | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash } }
$beforeHashes = @(Snapshot $sourceDir)
$format = Invoke-Host @('plan-validate','--plan',$plan)
if ($format.operations -ne 1) { throw 'Unexpected operation count' }
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes[0].pathSemantic -notlike '*visual-surface-material-only*' -or $dry.changes[0].width -ne 3 -or
    $dry.changes[0].controlPoints.Count -ne 4 -or $dry.changes[0].rasterizedCenterSamples -lt 20 -or (Test-Path -LiteralPath (Split-Path -Parent $out)) -or
    (Compare-Object $beforeHashes @(Snapshot $sourceDir))) { throw 'Road dry-run or source protection failed' }
Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$first = Invoke-Host @('inspect-land-tile','--map',$out,'--at=-18,0')
$middle = Invoke-Host @('inspect-land-tile','--map',$out,'--at=0,0')
$last = Invoke-Host @('inspect-land-tile','--map',$out,'--at=18,0')
$expected = 'biome_temperate_deciduous\sand\sand_pebble_beach_a'
if ($first.material -cne $expected -or $middle.material -cne $expected -or $last.material -cne $expected) { throw 'Road centerline did not persist' }
if (Compare-Object $beforeHashes @(Snapshot $sourceDir)) { throw 'Input bundle changed' }
[pscustomobject]@{ path=$out; semantic='visual-surface-material-only'; width=3; controlPoints=4; first=$first.material; middle=$middle.material; last=$last.material; sourceHashesUnchanged=$true } | ConvertTo-Json
