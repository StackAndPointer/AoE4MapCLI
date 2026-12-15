$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$film = Join-Path $repoRoot 'skills/aoe4-battle-film'
$run = Join-Path $repoRoot ('artifacts/battle-film-' + [guid]::NewGuid().ToString('N'))
$plan = Join-Path $film 'references/reel.json'
foreach ($spec in 'draft', 'hd') {
    $dir = Join-Path $run $spec
    $options = @()
    $fps = 24
    if ($spec -eq 'draft') {
        $options = @('--preview')
        $fps = 12
    }
    python -X utf8 "$film/scripts/reel.py" $plan $dir @options | Out-Host
    if ($LASTEXITCODE) { throw "Could not compile $spec" }
    $timeline = Get-Content -Raw "$dir/timeline.json" | ConvertFrom-Json
    $camera = & $exe camera-path-validate --camera-path "$dir/camera.json" --fps $fps | ConvertFrom-Json
    if ($LASTEXITCODE -or !$camera.ok -or $timeline.fps -ne $fps -or $timeline.editFrames -ne 12 * $fps -or
        $camera.frames -ne $timeline.sourceFrames -or $camera.duration -ne 13.5) { throw "Bad $spec timing" }
}

# The first cut is one frame late; the second one is on time.
$video = "$run/take-$([char]0x5c71).mp4"
& ffmpeg -v error -f lavfi -i 'color=black:size=160x90:rate=24:duration=13.5' `
    -f lavfi -i 'sine=frequency=440:sample_rate=48000:duration=13.5' `
    -vf "drawbox=color=white:t=fill:enable='between(n,133,239)'" `
    -af 'loudnorm=I=-16:TP=-2:LRA=7' -c:v libx264 -pix_fmt yuv420p -c:a aac -ar 48000 -ac 2 $video
if ($LASTEXITCODE) { throw 'Could not create test footage' }
$cuts = python -X utf8 "$film/scripts/conform.py" $video "$run/hd/timeline.json" | ConvertFrom-Json
if ($LASTEXITCODE -or ($cuts.shots.shift -join ',') -ne '0,1,0' -or $cuts.shots[1].sourceIn -ne 138) {
    throw 'Failed to conform hard cuts with handles'
}
$check = @('-X', 'utf8', "$film/scripts/verify.py", $video, '--size', '160x90', '--frames', '324',
           '--chapters', '0', '--srt', "$run/captions.srt")
"1`n00:00:00,000 --> 00:00:01,500`nMountain trail" | Set-Content -LiteralPath "$run/captions.srt" -Encoding utf8
$report = python @check | ConvertFrom-Json
if ($LASTEXITCODE -or !$report.ok -or $report.cues -ne 1 -or $report.file -ne (Resolve-Path $video).Path -or
    $report.sha256 -ne (Get-FileHash $video).Hash) {
    throw "Film verification failed: $($report.errors)"
}
$second = "2`n00:00:13,000 --> 00:00:14,000`nCamp gate"
$first = Get-Content -Raw "$run/captions.srt"
$second | Add-Content -LiteralPath "$run/captions.srt" -Encoding utf8
$merged = python @check | ConvertFrom-Json
if ($LASTEXITCODE -ne 1 -or $merged.errors[0] -notmatch 'missing blank line') { throw 'Expected SRT separator error' }
"$first`n$second" | Set-Content -LiteralPath "$run/captions.srt" -Encoding utf8
$invalid = python @check | ConvertFrom-Json
if ($LASTEXITCODE -ne 1 -or $invalid.errors[0] -notmatch 'SRT cue 2') { throw 'Expected SRT range error' }
$timeline.shots[1].cut = 100
$timeline | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$run/ambiguous.json" -Encoding utf8
$weak = python -X utf8 "$film/scripts/conform.py" $video "$run/ambiguous.json" | ConvertFrom-Json
if ($LASTEXITCODE -ne 1 -or $weak.review[0] -notmatch 'ambiguous') { throw 'Expected manual cut review' }
[pscustomobject]@{ok=$true;frames=$report.frames;shifts=$cuts.shots.shift;negativeCases=3} | ConvertTo-Json
