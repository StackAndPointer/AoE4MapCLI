param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plans = Join-Path $repoRoot 'samples/plans'
$run = Join-Path $repoRoot ('artifacts/impass-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Command) {
    $result = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
function Get-Snapshot([string] $Path) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Path) -Recurse -File | Sort-Object FullName |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Read-Impass([string] $Path, [string] $At = '24,0') {
    Invoke-Host @('inspect-impass','--map',$Path,'--query','infantry',"--at=$At")
}
if (!$Map) {
    $Map = Join-Path $run 'fixture/smoke.scenario'
    Invoke-Host @('new-fixture','--with-starts','--out',$Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$blockedPath = Join-Path (Join-Path $run 'blocked') (Split-Path -Leaf $Map)
$clearedPath = Join-Path (Join-Path $run 'cleared') (Split-Path -Leaf $Map)
$sourceHashes = @(Get-Snapshot $Map)
$catalog = Invoke-Host @('list-pass-types','--map',$Map)
if (@($catalog.passTypes | Where-Object name -ceq 'infantry').Count -ne 1) { throw 'Missing infantry class' }
$blockPlan = Join-Path $plans 'block-infantry.json'
$clearPlan = Join-Path $plans 'clear-infantry-block.json'
foreach ($plan in @($blockPlan,$clearPlan)) {
    $validation = Invoke-Host @('plan-validate','--plan',$plan)
    if ($validation.operations -ne 1) { throw 'Unexpected plan operation count' }
}
$before = Read-Impass $Map
if ($before.blocked -ne $false) { throw 'Test point starts blocked' }
$dry = Invoke-Host @('apply','--map',$Map,'--plan',$blockPlan,'--dry-run')
if (!$dry.dryRun -or $dry.changes[0].previousCenterBlocked -ne $false -or $dry.changes[0].blocked -ne $true -or
    $dry.changes[0].size -ne 3 -or (Test-Path -LiteralPath (Split-Path -Parent $blockedPath)) -or
    (Compare-Object $sourceHashes @(Get-Snapshot $Map))) { throw 'Unexpected preview or source changes' }
Invoke-Host @('apply','--map',$Map,'--plan',$blockPlan,'--out',$blockedPath) | Out-Null
$afterPaint = Read-Impass $blockedPath
if ($afterPaint.blocked -ne $true) { throw 'Written block did not persist' }
$neighborBefore = Read-Impass $Map '28,0'
$neighborAfter = Read-Impass $blockedPath '28,0'
if ($neighborBefore.blocked -ne $neighborAfter.blocked) { throw 'Outside cell changed' }
$blockedHashes = @(Get-Snapshot $blockedPath)
Invoke-Host @('apply','--map',$blockedPath,'--plan',$clearPlan,'--out',$clearedPath) | Out-Null
$afterClear = Read-Impass $clearedPath
if ($afterClear.blocked -ne $false) { throw 'Cleared block did not persist' }
if ((Compare-Object $sourceHashes @(Get-Snapshot $Map)) -or (Compare-Object $blockedHashes @(Get-Snapshot $blockedPath))) {
    throw 'A source bundle changed'
}
[pscustomobject]@{ blockedMap=$blockedPath; clearedMap=$clearedPath; cellX=$before.cellX; cellY=$before.cellY;
    original=$before.blocked; blocked=$afterPaint.blocked; cleared=$afterClear.blocked; sourceHashesUnchanged=$true } | ConvertTo-Json
