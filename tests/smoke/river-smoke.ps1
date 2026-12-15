param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/river-and-ford.json'
$run = Join-Path $repoRoot ('artifacts/river-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) {
    $result = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
if (!$Map) {
    $Map = Join-Path $run 'fixture/smoke.scenario'
    Invoke-Host @('new-fixture','--with-starts','--out',$Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$sourceDir = Split-Path -Parent $Map
$out = Join-Path (Join-Path $run 'edited') (Split-Path -Leaf $Map)
function Get-Snapshot {
    Get-ChildItem -LiteralPath $sourceDir -Recurse -File | Sort-Object FullName | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$before = @(Get-Snapshot)
$validate = Invoke-Host @('plan-validate','--plan',$plan)
if ($validate.operations -ne 2) { throw 'Invalid river plan' }
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes[0].op -ne 'importHeightMap' -or $dry.changes[1].op -ne 'importWaterHeightMap' -or
    $dry.changes[1].before.Count -ne 25 -or (Test-Path -LiteralPath (Split-Path -Parent $out))) { throw 'Invalid river preview' }
if (Compare-Object $before @(Get-Snapshot)) { throw 'River dry-run changed source bundle' }
Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$land = (Invoke-Host @('sample-heights','--map',$out)).samples
$water = (Invoke-Host @('sample-water-heights','--map',$out)).samples
if ($land.Count -ne 25 -or $water.Count -ne 25) { throw 'Unexpected sample count' }
function DepthAt([int] $Index) {
    if ($land[$Index].x -ne $water[$Index].x -or $land[$Index].z -ne $water[$Index].z) { throw 'Mismatched sample grids' }
    [double]$water[$Index].height - [double]$land[$Index].height
}
$deep = DepthAt 2
$shallow = DepthAt 12
$bank = DepthAt 10
if ($deep -lt 5 -or $shallow -le 0 -or $shallow -ge 1 -or $bank -gt 0) {
    throw "Unexpected profile: deep=$deep shallow=$shallow bank=$bank"
}
if (Compare-Object $before @(Get-Snapshot)) { throw 'River apply changed source bundle' }
[pscustomobject]@{path=$out;deepWaterDepth=$deep;shallowWaterDepth=$shallow;bankWaterMinusLand=$bank;sourceHashesUnchanged=$true} | ConvertTo-Json
