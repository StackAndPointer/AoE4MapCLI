param(
    [Parameter(Mandatory)][string] $Map,
    [Parameter(Mandatory)][string] $Project
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$Project = (Resolve-Path -LiteralPath $Project).Path
$run = Join-Path $repoRoot ('artifacts/river-game-controls-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$plan = Join-Path $repoRoot 'samples/plans/river-game-controls.json'
$scenario = Join-Path $run ('map/' + (Split-Path -Leaf $Map))
function Invoke-Bridge([string] $Label, [string[]] $Arguments) {
    $raw = & $exe @Arguments 2> (Join-Path $run "$Label.log")
    if ($LASTEXITCODE -ne 0) { throw "BridgeHost failed at $Label; see $run" }
    $raw | Set-Content -LiteralPath (Join-Path $run "$Label.json") -Encoding utf8
    $raw | ConvertFrom-Json
}
function SourceHashes {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -File -Force |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$before = @(SourceHashes)
$validated = Invoke-Bridge 'plan-validate' @('plan-validate','--plan',$plan)
if ($validated.operations -ne 6) { throw 'Unexpected control plan operation count.' }
$dry = Invoke-Bridge 'dry-run' @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 6 -or (Test-Path -LiteralPath (Split-Path -Parent $scenario)) -or
    (Compare-Object $before @(SourceHashes))) { throw 'Invalid dry-run or source hash changed.' }
Invoke-Bridge 'apply' @('apply','--map',$Map,'--plan',$plan,'--out',$scenario) | Out-Null
$opened = Invoke-Bridge 'inspect' @('inspect','--map',$scenario)
$p1 = @($opened.playerStarts | Where-Object playerId -eq 1)
$p2 = @($opened.playerStarts | Where-Object playerId -eq 2)
if ($opened.scenarioType -cne 'Multiplayer' -or $p1.Count -ne 1 -or $p2.Count -ne 1 -or
    $p1[0].position.x -ne -35 -or $p1[0].position.z -ne 3 -or $p2[0].position.x -ne 36 -or
    $p2[0].position.z -ne -35) { throw 'Multiplayer start readback differs.' }
$entities = Invoke-Bridge 'entities' @('inspect-entities','--map',$scenario,'--query','RiverAcceptance')
$gold = @($entities.entities | Where-Object blueprint -ceq 'resource_gold_deposit_small')
$bridge = @($entities.entities | Where-Object blueprint -ceq 'bridge_west_stone_long')
if ($entities.total -ne 2 -or $gold.Count -ne 1 -or $bridge.Count -ne 1 -or $gold[0].position.x -ne -33 -or
    $gold[0].position.z -ne -13 -or $bridge[0].position.x -ne 0 -or $bridge[0].position.z -ne 25) {
    throw 'Gold or bridge entity readback differs.'
}
$roads = Invoke-Bridge 'roads' @('inspect-road-splines','--map',$scenario,'--query','East Bank Control')
if ($roads.total -ne 1 -or $roads.roads[0].width -ne 4 -or $roads.roads[0].points.Count -ne 4 -or
    (Compare-Object $before @(SourceHashes))) { throw 'Road readback differs or source input changed.' }
$built = & (Join-Path $PSScriptRoot 'crafted-build-smoke.ps1') -Project $Project -Map $scenario -RenderMinimap | ConvertFrom-Json
if (!$built.sourceHashesUnchanged -or !$built.scenarioBurned -or !$built.minimapBurned) { throw 'Incomplete packaging verification.' }
$summary = [pscustomobject]@{ map=$scenario; bridgePosition=$bridge[0].position; goldPosition=$gold[0].position;
    sourceHashesUnchanged=$true; packaging=$built; gameplayVerified=$false }
$summary | ConvertTo-Json -Depth 10 | Tee-Object -FilePath (Join-Path $run 'summary.json')
