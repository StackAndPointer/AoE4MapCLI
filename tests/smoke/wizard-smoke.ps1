$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$run = Join-Path $repoRoot ('artifacts/wizard-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$dest = Join-Path $run 'custom/map.scenario'
foreach ($bad in '--starts=17','--playable-size=112','--playable-size=96x192','--default-height=-1') {
    & $exe new-fixture --out $dest $bad 2>$null | Out-Null
    if ($LASTEXITCODE -ne 1 -or (Test-Path $dest)) { throw "Unexpected acceptance of $bad" }
}
$created = & $exe new-fixture --terrain-size 192x160 --playable-size 128x96 --default-height 8 --starts 4 --template default --out $dest | ConvertFrom-Json
if ($LASTEXITCODE -or $created.playerStarts.Count -ne 4 -or $created.playableWidth -ne 128 -or $created.playableHeight -ne 96) {
    throw 'Incorrect new map settings.'
}
$points = & $exe sample-heights --map $dest '--at=0,0;36,24;-48,-32' | ConvertFrom-Json
if ($LASTEXITCODE -or $points.samples.Count -ne 3 -or @($points.samples | Where-Object { [Math]::Abs($_.height-8) -gt 0.025 }).Count) {
    throw 'Terrain default height was not preserved.'
}
@{path=$dest;starts=$created.playerStarts.Count;heights=$points.samples.height} | ConvertTo-Json
