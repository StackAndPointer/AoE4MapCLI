param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plans = Join-Path $repoRoot 'samples/plans'
$run = Join-Path $repoRoot ('artifacts/ford-route-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) { $result = & $exe @Command; if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }; $result | ConvertFrom-Json }
$Map = (Resolve-Path -LiteralPath $Map).Path
$source = Split-Path -Parent $Map
$blocked = Join-Path (Join-Path $run 'blocked') (Split-Path -Leaf $Map)
$cleared = Join-Path (Join-Path $run 'cleared') (Split-Path -Leaf $Map)
function Snapshot([string] $dir) { Get-ChildItem -LiteralPath $dir -Recurse -File -Force | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash } }
function Read-Route([string] $path) { Invoke-Host @('inspect-impass-path','--map',$path,'--query','infantry','--at=-18,0;-6,0;6,0;18,0') }
$hashes = @(Snapshot $source)
$before = Read-Route $Map
if ($before.sampledCells -lt 30 -or $before.blockedCells -ne 0) { throw 'Baseline route must be clear with at least 30 grid samples' }
$plan = Join-Path $plans 'paint-ford-infantry.json'
$clearPlan = Join-Path $plans 'clear-ford-infantry.json'
foreach($p in @($plan,$clearPlan)) { $valid = Invoke-Host @('plan-validate','--plan',$p); if($valid.operations -ne 1) { throw 'Invalid path plan' } }
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes[0].sampledCells -lt 30 -or $dry.changes[0].pathSemantic -notlike '*manual-passability-override*' -or
    (Test-Path -LiteralPath (Split-Path -Parent $blocked)) -or (Compare-Object $hashes @(Snapshot $source))) { throw 'Path dry-run did not protect source' }
Invoke-Host @('apply','--map',$Map,'--plan',$plan,'--out',$blocked) | Out-Null
$afterBlock = Read-Route $blocked
if ($afterBlock.blockedCells -ne $afterBlock.sampledCells) { throw 'Blocked override did not cover entire route after independent reopen' }
$blockedHashes = @(Snapshot (Split-Path -Parent $blocked))
Invoke-Host @('apply','--map',$blocked,'--plan',$clearPlan,'--out',$cleared) | Out-Null
$afterClear = Read-Route $cleared
if ($afterClear.blockedCells -ne 0) { throw 'Route erase did not persist after independent reopen' }
if ((Compare-Object $hashes @(Snapshot $source)) -or (Compare-Object $blockedHashes @(Snapshot (Split-Path -Parent $blocked)))) { throw 'An input bundle changed' }
[pscustomobject]@{ blocked=$blocked; cleared=$cleared; sampledCells=$before.sampledCells; originalBlocked=$before.blockedCells; afterBlock=$afterBlock.blockedCells;
    afterClear=$afterClear.blockedCells; sourceBundlesUnchanged=$true } | ConvertTo-Json
