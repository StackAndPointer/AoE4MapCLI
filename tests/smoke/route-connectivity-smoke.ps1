param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/route-connectivity-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$output = Join-Path $run ('blocked/' + (Split-Path -Leaf $Map))
$plan = Join-Path $run 'wall.json'
@{schemaVersion=1;operations=@(@{op='paintImpassPath';passType='infantry';blocked=$true;points=@(@{x=0;z=-4},@{x=0;z=4})})} |
    ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $plan -Encoding utf8
function Invoke-Cli([string[]] $Command) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $raw = & $exe @Command 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $raw | ConvertFrom-Json
}
function Snapshot {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Route([string] $InputMap, [string] $Pass, [string] $At) {
    $result = Invoke-Cli @('inspect-route-connectivity','--map',$InputMap,'--query',$Pass,"--at=$At")
    if (!$result.ok -or $result.passType -ne $Pass -or $result.gameplayVerified -ne $false -or $result.method -ne 'editor-impass-grid-4-neighbor') {
        throw "Unexpected method or type: $Pass"
    }
    $result
}
$hash = @(Snapshot)
$straight = '-5,0;5,0;-6,-4;6,4'
$baseline = Route $Map 'infantry' $straight
if (!$baseline.connected -or $baseline.pathSteps -ne 10 -or $baseline.route.Count -ne 2) { throw 'Expected flat unobstructed baseline' }
$vehicleBaseline = Route $Map 'vehicle' $straight
if (!$vehicleBaseline.connected -or $vehicleBaseline.pathSteps -ne 10) { throw 'Unexpected vehicle baseline' }
$dry = Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 1 -or !$dry.changes[0].requestedBlocked -or
    (Test-Path -LiteralPath (Split-Path -Parent $output)) -or (Compare-Object $hash @(Snapshot))) { throw 'Invalid impass preview' }
Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--out',$output) | Out-Null
$narrow = Route $output 'infantry' $straight
if ($narrow.connected -or $narrow.reason -ne 'no_path_in_region' -or $narrow.blockedCells -lt 9 -or $narrow.route.Count -ne 0) {
    throw 'Infantry crossed the full-width barrier'
}
$wide = Route $output 'infantry' '-5,0;5,0;-6,-7;6,7'
if (!$wide.connected -or $wide.pathSteps -le $baseline.pathSteps -or $wide.route.Count -lt 4 -or
    @($wide.route | Where-Object { [Math]::Abs($_.z) -gt 4 }).Count -eq 0) { throw 'Infantry did not route around the mask barrier' }
$vehicle = Route $output 'vehicle' $straight
if (!$vehicle.connected -or $vehicle.pathSteps -ne $vehicleBaseline.pathSteps) { throw 'Infantry-only override unexpectedly blocked vehicle' }
$endpoint = Route $output 'infantry' '0,0;5,0;-6,-4;6,4'
if ($endpoint.connected -or $endpoint.reason -ne 'start_blocked' -or !$endpoint.start.blocked) { throw 'Expected blocked start result' }
if (Compare-Object $hash @(Snapshot)) { throw 'Source changed' }
[pscustomobject]@{path=$output;baselineSteps=$baseline.pathSteps;boundedBarrier=$narrow.reason;detourSteps=$wide.pathSteps;
    detour=$wide.route;vehicleSteps=$vehicle.pathSteps;blockedEndpoint=$endpoint.reason;sourceHashesUnchanged=$true;gameplayVerified=$false} | ConvertTo-Json -Depth 8
