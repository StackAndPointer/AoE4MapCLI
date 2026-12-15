$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$run = Join-Path $repoRoot ('artifacts/rectangular-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
foreach ($bad in '160x','x128','159x128','160x128x144','160x1040') {
    $invalid = Join-Path $run 'invalid/map.scenario'
    $message = & $exe new-fixture --terrain-size $bad --out $invalid 2>&1
    if ($LASTEXITCODE -ne 1 -or ($message -join ' ') -notmatch 'SIZE or WIDTHxHEIGHT' -or
        (Test-Path -LiteralPath (Split-Path -Parent $invalid))) { throw "Unexpected response for rectangular dimensions: $bad" }
}
function Invoke-MapCli([string[]]$Command) {
    $raw = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }
    $raw | ConvertFrom-Json
}
$map = Join-Path $run 'fixture/map.scenario'
$created = Invoke-MapCli @('new-fixture','--terrain-size','160x128','--out',$map)
$opened = Invoke-MapCli @('inspect','--map',$map)
foreach ($summary in $created,$opened) {
    if ($summary.width -ne 161 -or $summary.height -ne 129 -or $summary.playableWidth -ne 128 -or
        $summary.playableHeight -ne 96 -or $summary.cellSize -ne 1) { throw 'Rectangular scenario dimensions did not persist' }
}
[pscustomobject]@{path=$map; width=$opened.width; height=$opened.height; playableWidth=$opened.playableWidth; playableHeight=$opened.playableHeight; rejectedDimensions=5} | ConvertTo-Json
