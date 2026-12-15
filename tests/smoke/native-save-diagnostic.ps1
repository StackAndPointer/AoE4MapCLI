# Opt-in stress test: creates a maximum-size map and may leave a diagnostic bundle.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$run = Join-Path $repoRoot ('artifacts/native-save-diagnostic-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$out = Join-Path $run 'result/fixture.scenario'
$stderr = Join-Path $run 'stderr.log'
$stdout = Join-Path $run 'stdout.json'
$PSNativeCommandUseErrorActionPreference = $false
& $exe new-fixture --terrain-size 1024 --out $out > $stdout 2> $stderr
$status = $LASTEXITCODE
$trace = Get-Content -Raw -LiteralPath $stderr
$stages = @([regex]::Matches($trace, '(?m)^stage=([^\r\n]+)') | ForEach-Object { $_.Groups[1].Value })
if ($trace -notmatch 'Editor limits:' -or
    ($trace -notmatch 'Requested terrain 1024x1024.*installed ScenarioEditor' -and
     ($trace -notmatch 'Create request:.*terrain=1024x1024.*playable=992x992.*chunk=32' -or $trace -notmatch 'Staging bundle:'))) {
    throw "Missing context for maximum-size scenario: $stderr"
}
$published = Test-Path -LiteralPath $out
if (($status -ne 0 -and (Test-Path -LiteralPath (Split-Path -Parent $out))) -or ($status -eq 0 -and !$published)) {
    throw "Process result disagrees with published bundle: $stderr"
}
[pscustomobject]@{processExit=$status; lastScenarioStage=($stages | Select-Object -Last 1); outputPublished=$published;
    managedFailure=($trace -match 'FAILED stage='); stderr=$stderr; stdout=$stdout} | ConvertTo-Json
