param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$bundle = Split-Path -Parent $Map
$run = Join-Path $repoRoot ('artifacts/minimap-render-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot {
    Get-ChildItem -LiteralPath $bundle -Recurse -File -Force | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$before = @(Snapshot)
$image = Join-Path $run 'render/river.tga'
$log = Join-Path $run 'render.log'
$result = & $exe export-minimap --map $Map --out $image 2>$log
if ($LASTEXITCODE) { throw "Native render exited $LASTEXITCODE; see $log" }
$summary = $result | ConvertFrom-Json
if (!$summary.ok -or $summary.format -ne 'tga' -or $summary.origin -ne 'native-editor-renderer' -or
    $summary.editorViewportVerified -ne $false -or $summary.gamePackageVerified -ne $false) { throw 'Unexpected render summary' }
$raw = [IO.File]::ReadAllBytes($image)
$w = [BitConverter]::ToUInt16($raw,12)
$h = [BitConverter]::ToUInt16($raw,14)
if ($w -ne $summary.width -or $h -ne $summary.height -or $w -lt 128 -or $h -lt 128 -or $raw[2] -ne 2 -or
    (Get-FileHash -LiteralPath $image -Algorithm SHA256).Hash -ne $summary.sha256) { throw 'Native image size/type/SHA mismatch' }
# The renderer should depict the test map, not just return a nonuniform default tile.
$pixelBytes = [int]($raw[16] / 8)
$offset = 18 + $raw[0]
$colors = [System.Collections.Generic.HashSet[int]]::new()
for ($i=0; $i -lt ($w*$h); $i++) {
    $p = $offset + $i*$pixelBytes
    $rgb = ([int]$raw[$p+2] -shl 16) -bor ([int]$raw[$p+1] -shl 8) -bor $raw[$p]
    [void]$colors.Add($rgb)
}
if ($colors.Count -lt 32 -or (Compare-Object $before @(Snapshot))) { throw 'Unexpected image colors or modified source bundle' }
[pscustomobject]@{path=$image;width=$w;height=$h;sha256=$summary.sha256;uniqueRgb=$colors.Count;
    sourceHashesUnchanged=$true;editorViewportVerified=$false;gamePackageVerified=$false} | ConvertTo-Json
