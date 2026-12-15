param([Parameter(Mandatory)][string] $Project, [switch] $GentleShore)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Project = (Resolve-Path -LiteralPath $Project).Path
$run = Join-Path $repoRoot ('artifacts/lake-game-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$stem = if ($GentleShore) { 'lake_gentle_shore' } else { 'lake_control' }
$base = Join-Path $run "base/$stem.scenario"
$log = Join-Path $run 'fixture.log'
$fixture = & $exe new-fixture --scenario-type Multiplayer --with-starts --out $base 2> $log
if ($LASTEXITCODE) { throw "Multiplayer fixture failed; see $log" }
$fixture | Set-Content -LiteralPath (Join-Path $run 'fixture.json') -Encoding utf8
$fixture = $fixture | ConvertFrom-Json
if ($fixture.scenarioType -cne 'Multiplayer' -or $fixture.playerStarts.Count -ne 2) { throw 'Wrong fixture type or starts.' }
function Snapshot([string] $map) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $map) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Invoke-Cli([string] $label, [string[]] $arguments) {
    $log = Join-Path $run "$label.log"
    $raw = & $exe @arguments 2> $log
    if ($LASTEXITCODE) { throw "BridgeHost $label exited $LASTEXITCODE; see $log" }
    $raw | Tee-Object -FilePath (Join-Path $run "$label.json") | ConvertFrom-Json
}
function Apply-Variant([string] $name, [string] $inputMap, [hashtable[]] $ops) {
    $nextMap = Join-Path $run "$name/$stem.scenario"
    $plan = Join-Path $run "$name.plan.json"
    @{schemaVersion=1;operations=$ops} | ConvertTo-Json -Depth 9 | Set-Content -LiteralPath $plan -Encoding ascii
    $before = @(Snapshot $inputMap)
    $dry = Invoke-Cli "$name-preview" @('apply','--map',$inputMap,'--plan',$plan,'--dry-run')
    if (!$dry.dryRun -or $dry.changes.Count -ne $ops.Count -or (Test-Path -LiteralPath (Split-Path -Parent $nextMap)) -or
        (Compare-Object $before @(Snapshot $inputMap))) { throw "Unexpected $name preview or source change" }
    Invoke-Cli "$name-save" @('apply','--map',$inputMap,'--plan',$plan,'--out',$nextMap) | Out-Null
    if (Compare-Object $before @(Snapshot $inputMap)) { throw "Input to $name changed" }
    $nextMap
}
function Write-Gray8([string] $name, [int] $side, [byte[]] $pixels) {
    $bitmap = [Windows.Media.Imaging.BitmapSource]::Create($side,$side,96,96,[Windows.Media.PixelFormats]::Gray8,$null,$pixels,$side)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.File]::Create((Join-Path $run $name))
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
}
if (!$GentleShore) {
    $lake = & (Join-Path $PSScriptRoot 'lake-smoke.ps1') -Map $base | Tee-Object -FilePath (Join-Path $run 'lake.json') | ConvertFrom-Json
} else {
    Add-Type -AssemblyName PresentationCore
    if ($fixture.width -ne 129 -or $fixture.height -ne 129 -or $fixture.playableWidth -ne 96 -or $fixture.playableHeight -ne 96) {
        throw 'Unexpected fixture dimensions for the lake profile.'
    }
    $original = @(Snapshot $base)
    $side = $fixture.width; $center = ($side - 1) / 2
    $land = [byte[]]::new($side*$side); $water = [byte[]]::new($side*$side)
    for ($j=0; $j -lt $side; $j++) {
        for ($i=0; $i -lt $side; $i++) {
            $r = [Math]::Sqrt([Math]::Pow($i-$center,2) + [Math]::Pow($j-$center,2))
            # Range 0..20 m; 5 m basin, 0.30 m/m bank, 13 m outer plateau.
            $ground = [Math]::Min(13.0, 5.0 + 0.30 * [Math]::Max(0,$r - 6))
            $land[$j*$side+$i] = [byte][Math]::Round(255*$ground/20.0)
            $water[$j*$side+$i] = 128
        }
    }
    Write-Gray8 'gentle-land.png' $side $land
    Write-Gray8 'gentle-water.png' $side $water
    $terrain = Apply-Variant 'terrain' $base @(
        @{op='importHeightMap';image='gentle-land.png';minHeight=0;maxHeight=20},
        @{op='importWaterHeightMap';image='gentle-water.png';minHeight=0;maxHeight=20})
    # Prepare setPlayerStart from the already-saved terrain so it samples the new plateau.
    $final = Apply-Variant 'starts' $terrain @(
        @{op='setPlayerStart';playerId=1;x=-35;z=29},
        @{op='setPlayerStart';playerId=2;x=35;z=-29})
    $reopen = Invoke-Cli 'reopen' @('inspect','--map',$final)
    $at = '--at=0,0;16,0;22,0;26,0;32,0;-35,29;35,-29'
    $h = Invoke-Cli 'sample-land' @('sample-heights','--map',$final,$at)
    $w = Invoke-Cli 'sample-water' @('sample-water-heights','--map',$final,$at)
    if ($h.samples.Count -ne 7 -or $w.samples.Count -ne 7 -or $reopen.playerStarts.Count -ne 2) { throw 'Invalid sample or start count' }
    $depths = for ($i=0; $i -lt 7; $i++) {
        if ($h.samples[$i].x -ne $w.samples[$i].x -or $h.samples[$i].z -ne $w.samples[$i].z) { throw 'Unaligned height samples' }
        [double]$w.samples[$i].height - [double]$h.samples[$i].height
    }
    if ($depths[0] -lt 4 -or $depths[1] -lt 1 -or [Math]::Abs($depths[2]) -gt 0.6 -or
        $depths[3] -gt -0.5 -or $depths[4] -gt -2) { throw "Unexpected lake profile: $depths" }
    $areas = for ($i=0; $i -lt 2; $i++) {
        $start = $reopen.playerStarts | Where-Object playerId -eq ($i+1)
        $sample = $h.samples[$i+5]
        if ($start.position.x -ne $sample.x -or $start.position.z -ne $sample.z -or
            [Math]::Abs($start.position.y - $sample.height) -gt 0.05 -or $depths[$i+5] -gt -2) { throw "Invalid start $($i+1) on shelf" }
        $x=$sample.x; $z=$sample.z
        $area = Invoke-Cli "start-area-$($i+1)" @('inspect-terrain-area','--map',$final,"--at=$($x-7),$($z-7);$($x+7),$($z+7)",'--step','1')
        if ($area.wetSamples -ne 0 -or $area.relief -gt 0.1 -or $area.sampleCount -ne 225) { throw "Start $($i+1) lacks a flat dry 14 m square" }
        $area
    }
    if (Compare-Object $original @(Snapshot $base)) { throw 'Original fixture changed' }
    $lake = [pscustomobject]@{map=$final; centerWaterDepth=$depths[0]; transect=$depths; startAreas=$areas; sourceHashesUnchanged=$true}
    $lake | ConvertTo-Json -Depth 9 | Set-Content -LiteralPath (Join-Path $run 'lake.json') -Encoding utf8
}
$build = & (Join-Path $PSScriptRoot 'crafted-build-smoke.ps1') -Map $lake.map -Project $Project -RenderMinimap |
    Tee-Object -FilePath (Join-Path $run 'build.json') | ConvertFrom-Json
[pscustomobject]@{map=$lake.map; lake=$lake; packaging=$build; gameplayVerified=$false} |
    ConvertTo-Json -Depth 10 | Tee-Object -FilePath (Join-Path $run 'summary.json')
