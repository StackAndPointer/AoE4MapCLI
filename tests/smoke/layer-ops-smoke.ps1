param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$renamePlan = Join-Path $repoRoot 'samples/plans/rename-layer.json'
$deletePlan = Join-Path $repoRoot 'samples/plans/delete-layer.json'
$run = Join-Path $repoRoot ('artifacts/layer-ops-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Arguments) {
    $result = & $exe @Arguments
    if ($LASTEXITCODE) { throw "BridgeHost command $($Arguments[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$sourceDir = Split-Path -Parent $Map
function Get-Snapshot { Get-ChildItem -LiteralPath $sourceDir -Recurse -File | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash } }
$beforeHashes = @(Get-Snapshot)
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$renamePlan,'--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 1 -or $dry.changes[0].op -ne 'renameLayer' -or $dry.changes[0].to -ne 'decorations') { throw 'Unexpected rename dry-run' }
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Rename dry-run changed source' }
$renameOut = Join-Path (Join-Path $run 'renamed') (Split-Path -Leaf $Map)
$renamed = Invoke-Host @('apply','--map',$Map,'--plan',$renamePlan,'--out',$renameOut)
if (!$renamed.ok -or !($renamed.summary.layers -contains 'decorations') -or ($renamed.summary.layers -contains 'resourcenodes')) { throw 'Rename did not persist' }
$renamedDir = Split-Path -Parent $renameOut
if (!(Test-Path -LiteralPath (Join-Path $renamedDir 'smoke/decorations.layer')) -or (Test-Path -LiteralPath (Join-Path $renamedDir 'smoke/resourcenodes.layer'))) { throw 'Rename layer file set is wrong' }
$deleteOut = Join-Path (Join-Path $run 'deleted') (Split-Path -Leaf $Map)
$deleted = Invoke-Host @('apply','--map',$renameOut,'--plan',$deletePlan,'--out',$deleteOut)
if (!$deleted.ok -or ($deleted.summary.layers -contains 'decorations')) { throw 'Delete did not persist' }
$deletedDir = Split-Path -Parent $deleteOut
if (Test-Path -LiteralPath (Join-Path $deletedDir 'smoke/decorations.layer')) { throw 'Deleted layer file remained' }
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Layer apply changed source' }
[pscustomobject]@{renamePath=$renameOut;deletePath=$deleteOut;sourceHashesUnchanged=$true;renameLayers=$renamed.summary.layers;deleteLayers=$deleted.summary.layers} | ConvertTo-Json -Depth 6
