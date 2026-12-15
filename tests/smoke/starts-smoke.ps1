$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/set-starts.json'
$run = Join-Path $repoRoot ('artifacts/starts-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$sourceDir = Join-Path $run 'fixture'
$map = Join-Path $sourceDir 'smoke.scenario'
$out = Join-Path $run 'edited/smoke.scenario'
function Invoke-Host([string[]] $Arguments) {
    $result = & $exe @Arguments
    if ($LASTEXITCODE) { throw "BridgeHost command $($Arguments[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
function Get-Snapshot {
    Get-ChildItem -LiteralPath $sourceDir -Recurse -File | Get-FileHash | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Assert-Starts($report) {
    foreach ($expected in @(@{id=1;x=-12.5;z=17.25}, @{id=2;x=18;z=-9.5})) {
        $matches = @($report.playerStarts | Where-Object playerId -eq $expected.id)
        if ($matches.Count -ne 1 -or [Math]::Abs($matches[0].position.x - $expected.x) -gt 0.01 -or
            [Math]::Abs($matches[0].position.z - $expected.z) -gt 0.01) { throw "Unexpected start for player $($expected.id)" }
    }
    if (($report.players | Where-Object playerId -eq 1000).teamId -ne 1) { throw 'Team edit did not persist' }
}
Invoke-Host @('new-fixture', '--with-starts', '--out', $map) | Out-Null
$before = @(Get-Snapshot)
$validated = Invoke-Host @('plan-validate', '--plan', $plan)
if ($validated.operations -ne 3) { throw 'Plan validation did not report three operations' }
$dry = Invoke-Host @('apply', '--map', $map, '--plan', $plan, '--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 3 -or $dry.changes[0].before.z -ne 0 -or $dry.changes[0].after.z -ne 17.25) { throw 'Unexpected dry run' }
if ((Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $before @(Get-Snapshot))) { throw 'Dry run wrote map files' }
$applied = Invoke-Host @('apply', '--map', $map, '--plan', $plan, '--out', $out)
Assert-Starts $applied.summary
$reopened = Invoke-Host @('inspect', '--map', $out)
Assert-Starts $reopened
if (Compare-Object $before @(Get-Snapshot)) { throw 'Source bundle changed' }
[pscustomobject]@{ path=$reopened.path; playerStarts=$reopened.playerStarts; sourceHashesUnchanged=$true } | ConvertTo-Json -Depth 6
