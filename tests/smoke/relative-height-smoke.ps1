param([Parameter(Mandatory)][string] $Map, [switch] $Water, [switch] $Gray16)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$kind = if ($Water) { 'water-' } else { '' }
$operation = if ($Water) { 'importWaterHeightMap' } else { 'importHeightMap' }
$changed = if ($Water) { 'sample-water-heights' } else { 'sample-heights' }
$run = Join-Path $repoRoot ('artifacts/relative-' + $kind + 'height-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$name = Split-Path -Leaf $Map
$source = Split-Path -Parent $Map
$added = Join-Path $run "added/$name"
$restored = Join-Path $run "restored/$name"
$points = '--at=-8,10;8,10;12,20;-12,4;13,20;-13,4;-8,-10;0,0'
$maxGray = if ($Gray16) { 65535 } else { 255 }
$midGray = if ($Gray16) { 30037 } else { 128 }
$gray = @($midGray,$maxGray,$maxGray,$midGray,0,0,0,0)
if ($Gray16) {
    Add-Type -AssemblyName PresentationCore
    $sourceMask = Join-Path $repoRoot 'samples/plans/height-local-mask.png'
    $stream = [IO.File]::OpenRead($sourceMask)
    try {
        $frame = [Windows.Media.Imaging.PngBitmapDecoder]::new($stream,
            [Windows.Media.Imaging.BitmapCreateOptions]::PreservePixelFormat,
            [Windows.Media.Imaging.BitmapCacheOption]::OnLoad).Frames[0]
        if ($frame.Format -ne [Windows.Media.PixelFormats]::Gray8) { throw 'Expected an 8-bit grayscale source mask' }
        $width = $frame.PixelWidth; $height = $frame.PixelHeight
        $pixels = [byte[]]::new($width*$height)
        $frame.CopyPixels($pixels,$width,0)
        $pixels16 = [byte[]]::new(2*$pixels.Length)
        for ($i=0; $i -lt $pixels.Length; $i++) {
            $value = if ($pixels[$i] -eq 128) { $midGray } else { [int]$pixels[$i]*257 }
            $pixels16[2*$i] = [byte]($value -band 255)
            $pixels16[2*$i+1] = [byte]($value -shr 8)
        }
        $bitmap = [Windows.Media.Imaging.BitmapSource]::Create($width,$height,96,96,[Windows.Media.PixelFormats]::Gray16,$null,$pixels16,2*$width)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $mask16 = [IO.File]::Create((Join-Path $run 'height-local-mask16.png'))
        try { $encoder.Save($mask16) } finally { $mask16.Dispose() }
    } finally { $stream.Dispose() }
}
function Invoke-Cli([string[]] $Command) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $result = & $exe @Command 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $result | ConvertFrom-Json
}
function Snapshot([string] $Path) {
    Get-ChildItem -LiteralPath $Path -Recurse -File -Force | Sort-Object FullName |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Apply-Relative([string] $Mode, [string] $InputMap, [string] $OutputMap) {
    $plan = Join-Path $repoRoot "samples/plans/${kind}height-$Mode.json"
    if ($Gray16) {
        $data = Get-Content -LiteralPath $plan -Raw | ConvertFrom-Json
        $data.operations[0].image = 'height-local-mask16.png'
        $plan = Join-Path $run "$Mode-gray16.json"
        $data | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $plan -Encoding utf8
    }
    $validated = Invoke-Cli @('plan-validate','--plan',$plan)
    if ($validated.operations -ne 1) { throw 'Expected one relative-height operation' }
    $dir = Split-Path -Parent $InputMap
    $hash = @(Snapshot $dir)
    $preview = Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--dry-run')
    $matching = @($preview.changes | Where-Object { $_.op -eq $operation -and $_.mode -eq $Mode -and $_.displacement -eq 4 -and $_.changedVertices -gt 0 -and $_.bitsPerPixel -eq $(if ($Gray16) { 16 } else { 8 }) })
    if (!$preview.dryRun -or $matching.Count -ne 1 -or (Compare-Object $hash @(Snapshot $dir)) -or
        (Test-Path -LiteralPath (Split-Path -Parent $OutputMap))) { throw "$Mode dry-run did not preserve input/output" }
    Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--out',$OutputMap) | Out-Null
    if (Compare-Object $hash @(Snapshot $dir)) { throw "$Mode changed its source bundle" }
}
$beforeSource = @(Snapshot $source)
Apply-Relative 'additive' $Map $added
Apply-Relative 'subtractive' $added $restored
$results = @(foreach ($command in 'sample-heights','sample-water-heights') {
    $before = (Invoke-Cli @($command,'--map',$Map,$points)).samples
    $higher = (Invoke-Cli @($command,'--map',$added,$points)).samples
    $final = (Invoke-Cli @($command,'--map',$restored,$points)).samples
    if ($before.Count -ne $gray.Count -or $higher.Count -ne $gray.Count -or $final.Count -ne $gray.Count) { throw 'Unexpected point count' }
    if ($command -eq "sample-heights" -and @($before.height | Select-Object -Unique).Count -lt 2) { throw "Land requires a varying baseline" }
    $deltas = @(for ($i = 0; $i -lt $gray.Count; $i++) {
        $delta = $higher[$i].height - $before[$i].height
        $expectedDelta = if ($command -eq $changed) { 4.0 * $gray[$i] / $maxGray } else { 0.0 }
        if ([Math]::Abs($delta - $expectedDelta) -gt .025 -or
            [Math]::Abs($final[$i].height - $before[$i].height) -gt .025) {
            throw "$command point $i unexpected baseline/delta/final: $($before[$i].height)/$delta/$($final[$i].height)"
        }
        $delta
    })
    [pscustomobject]@{ command=$command; deltas=$deltas; restored=$true }
})
if (Compare-Object $beforeSource @(Snapshot $source)) { throw 'Original map changed' }
[pscustomobject]@{ path=$restored; maskBits=$(if ($Gray16) { 16 } else { 8 }); results=$results; unchangedSource=$true } | ConvertTo-Json -Depth 8
