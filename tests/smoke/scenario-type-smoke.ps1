$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$run = Join-Path $repoRoot ('artifacts/scenario-type-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$invalid = Join-Path $run 'invalid/fixture.scenario'
foreach ($bad in 'Skirmish','1','Campaign,Multiplayer','--scenario-type') {
    $argsForBad = if ($bad -eq '--scenario-type') { @('new-fixture','--out',$invalid,$bad) } else { @('new-fixture','--out',$invalid,'--scenario-type',$bad) }
    $errorText = & $exe @argsForBad 2>&1
    if ($LASTEXITCODE -ne 1 -or ($errorText -join ' ') -notmatch 'requires new-fixture and Campaign, SingleplayerMod, or Multiplayer' -or
        (Test-Path -LiteralPath (Split-Path -Parent $invalid))) { throw "Invalid scenario type accepted: $bad" }
}
function Invoke-MapCli([string[]]$Command, [string]$LogPath) {
    $raw = & $exe @Command 2> $LogPath
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $LogPath" }
    $raw | ConvertFrom-Json
}
$results = @(foreach ($type in 'Campaign','SingleplayerMod','Multiplayer') {
    $map = Join-Path $run "$type/fixture.scenario"
    $logPath = Join-Path $run "$type-create.log"
    $created = Invoke-MapCli @('new-fixture','--scenario-type',$type.ToLowerInvariant(),'--terrain-size','128x160','--with-starts','--out',$map) $logPath
    $opened = Invoke-MapCli @('inspect','--map',$map) (Join-Path $run "$type-inspect.log")
    foreach ($result in $created,$opened) {
        if ($result.scenarioType -cne $type -or $result.width -ne 129 -or $result.height -ne 161 -or
            $result.playableWidth -ne 96 -or $result.playableHeight -ne 128 -or @($result.playerStarts).Count -ne 2) {
            throw "$type did not preserve requested type, dimensions or starts"
        }
        if ($type -ne 'Multiplayer') {
            $slots = @($result.players | Sort-Object playerId)
            if ($result.startLocation -ne 'Fixed' -or $result.winCondition -ne 'no_win_condition' -or
                $slots[0].status -ne 'Open' -or $slots[1].status -ne 'AI' -or @($slots | Select-Object -Skip 2 | Where-Object status -ne 'Closed').Count) {
                throw "$type single-player defaults did not persist"
            }
        }
    }
    $trace = Get-Content -LiteralPath $logPath -Raw
    foreach ($required in 'stage=Bundle.Staging','Create request: template=',"scenarioType=$type",'terrain=128x160','playable=96x128','chunk=16',
        'stage=ScenarioProxy.Save','stage=ScenarioBlueprint.SaveScenarioInfo','stage=Bundle.Verify','stage=Bundle.Publish') {
        if (!$trace.Contains($required)) { throw "$type missing trace: $required" }
    }
    [pscustomobject]@{type=$opened.scenarioType; starts=@($opened.playerStarts).Count; startLocation=$opened.startLocation; winCondition=$opened.winCondition; path=$map}
})
[pscustomobject]@{results=$results; rejectedTypes=4; traceVerified=$true} | ConvertTo-Json -Depth 6
