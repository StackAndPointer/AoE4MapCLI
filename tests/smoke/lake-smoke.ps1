param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/lake-and-shallows.json'
$run = Join-Path $repoRoot ('artifacts/lake-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) { $result = & $exe @Command; if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }; $result | ConvertFrom-Json }
if (!$Map) { $Map=Join-Path $run 'fixture/smoke.scenario'; Invoke-Host @('new-fixture','--with-starts','--out',$Map) | Out-Null }
$Map=(Resolve-Path -LiteralPath $Map).Path
$srcDir=Split-Path -Parent $Map
$out=Join-Path (Join-Path $run 'lake') (Split-Path -Leaf $Map)
function Snapshot([string] $dir) { Get-ChildItem -LiteralPath $dir -Recurse -File -Force | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash } }
$beforeHash=@(Snapshot $srcDir)
$valid=Invoke-Host @('plan-validate','--plan',$plan)
if($valid.operations -ne 2){throw 'Expected land and water height operations'}
$dry=Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if(!$dry.dryRun -or $dry.changes[0].op -ne 'importHeightMap' -or $dry.changes[1].op -ne 'importWaterHeightMap' -or
   (Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $beforeHash @(Snapshot $srcDir))){throw 'Invalid lake preview or source changes'}
Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$land=Invoke-Host @('sample-heights','--map',$out)
$water=Invoke-Host @('sample-water-heights','--map',$out)
if($land.samples.Count -ne 25 -or $water.samples.Count -ne 25){throw 'Expected 25 aligned land/water samples'}
function Depth([int] $i){ if($land.samples[$i].x -ne $water.samples[$i].x -or $land.samples[$i].z -ne $water.samples[$i].z){throw 'Sample coordinates differ'}; [double]$water.samples[$i].height - [double]$land.samples[$i].height }
$center=Depth 12
$edge=Depth 0
if($center -lt 5 -or $edge -ge 0){throw "Unexpected lake profile: center=$center edge=$edge"}
if(Compare-Object $beforeHash @(Snapshot $srcDir)){throw 'Source bundle changed'}
[pscustomobject]@{map=$out;centerWaterDepth=$center;outerWaterMinusLand=$edge;alignedSamples=25;sourceHashesUnchanged=$true;
    evidence='Bridge save/reopen height data only; no render, vessel pathfinding, or game-play validation'} | ConvertTo-Json
