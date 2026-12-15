param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
Add-Type -AssemblyName System.Drawing
$Map = (Resolve-Path -LiteralPath $Map).Path
$bundle = Split-Path -Parent $Map
$run = Join-Path $repoRoot ('artifacts/screenshot-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot {
    Get-ChildItem -LiteralPath $bundle -Recurse -File -Force | Sort-Object FullName |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Capture([string] $Name, [string[]] $Camera = @()) {
    $path = Join-Path $run "$Name/capture.png"
    $result = & $exe screenshot --map $Map --out $path @Camera 2>(Join-Path $run "$Name.stderr.log")
    if ($LASTEXITCODE) { throw "Screenshot $Name exited $LASTEXITCODE; see $run" }
    $summary = $result | ConvertFrom-Json
    if (!$summary.ok -or $summary.path -ne $path -or $summary.origin -ne 'native-scenario-viewport' -or
        $summary.format -ne 'png' -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $summary.sha256) {
        throw "Unexpected image metadata: $Name"
    }
    $bitmap = [Drawing.Bitmap]::new($path)
    try {
        if ($bitmap.Width -ne $summary.width -or $bitmap.Height -ne $summary.height) { throw "PNG dimensions differ: $Name" }
        $colors = [Collections.Generic.HashSet[int]]::new()
        for ($y = 0; $y -lt $bitmap.Height; $y += 5) {
            for ($x = 0; $x -lt $bitmap.Width; $x += 5) {
                $pixel = $bitmap.GetPixel($x, $y)
                if ($pixel.A -ne 255) { throw "Unexpected transparency: $Name" }
                [void]$colors.Add($pixel.ToArgb())
            }
        }
        if ($colors.Count -lt 32) { throw "Insufficient rendered colors: $Name" }
    } finally { $bitmap.Dispose() }
    $summary
}
if (Get-Process -Name EssenceEditor -ErrorAction SilentlyContinue) { throw 'Close Essence Editor before running this test.' }
$before = @(Snapshot)
$overview = Capture 'overview'
if ($overview.width -ne 1280 -or $overview.height -ne 720 -or $overview.camera.mode -ne 'overview') {
    throw 'Default screenshot did not use the overview and 1280x720.'
}
$t = $overview.camera.target
$distance = $overview.camera.eye.y - $t.y
$invariant = [Globalization.CultureInfo]::InvariantCulture
$eye = [string]::Format($invariant, '{0:F4},{1:F4},{2:F4}', ($t.x - 0.5 * $distance), ($t.y + 0.6 * $distance), ($t.z - 0.18 * $distance))
$target = [string]::Format($invariant, '{0:F4},{1:F4},{2:F4}', $t.x, $t.y, $t.z)
$detail = Capture 'detail' @('--width=1280','--height=720',"--eye=$eye","--target=$target")
if ($detail.camera.mode -ne 'explicit' -or $detail.sha256 -eq $overview.sha256) { throw 'Explicit view did not differ from overview.' }
$grid = Capture 'guides' @('--overlay=GridLines','--guides=playable,chunks')
if ($grid.overlay -ne 'GridLines' -or $grid.guides.Count -ne 2 -or $grid.sha256 -eq $overview.sha256) {
    throw 'Native grid and playable guides did not change overview.'
}
if (Compare-Object $before @(Snapshot)) { throw 'Source map bundle changed.' }
if (Get-Process -Name EssenceEditor -ErrorAction SilentlyContinue) { throw 'Unexpected Essence Editor process.' }
[pscustomobject]@{ path=$overview.path; overview=$overview; detail=$detail; sourceHashesUnchanged=$true; editorProcessAbsent=$true } | ConvertTo-Json -Depth 6
