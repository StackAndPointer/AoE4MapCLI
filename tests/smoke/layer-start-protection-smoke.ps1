param([Parameter(Mandatory)][string]$Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/layer-start-protection-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$hash = @(Snapshot)
foreach ($case in @(
    @{label='delete-start-layer';ops=@(@{op='deleteLayer';name='custom_starts'});expected='contains a player start marker'},
    @{label='rename-and-move-start';ops=@(@{op='renameLayer';from='custom_starts';to='archived_starts'},@{op='setPlayerStart';playerId=1;x=-19;z=8});expected='Start operation touches a layer being renamed or deleted'})) {
    $plan = Join-Path $run ($case.label + '.json')
    @{schemaVersion=1;operations=$case.ops} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $plan -Encoding utf8
    $log = Join-Path $run ($case.label + '.log')
    & $exe apply --map $Map --plan $plan --dry-run 2> $log | Out-Null
    if ($LASTEXITCODE -ne 1 -or (Get-Content -Raw -LiteralPath $log) -notmatch $case.expected) { throw "Expected rejection: $($case.label); see $log" }
}
if (Compare-Object $hash @(Snapshot)) { throw 'Source changed' }
[pscustomobject]@{rejectedCases=2;sourceHashesUnchanged=$true} | ConvertTo-Json
