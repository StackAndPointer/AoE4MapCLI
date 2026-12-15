param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$bundle = Split-Path -Parent $Map
$run = Join-Path $repoRoot ('artifacts/record-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot { Get-ChildItem -LiteralPath $bundle -Recurse -File -Force | Get-FileHash | ForEach-Object { $_.Path + ' ' + $_.Hash } }
$before = @(Snapshot)
$plan = Join-Path $run 'path.json'
Set-Content -LiteralPath $plan -Encoding utf8 -Value '{"schemaVersion":1,"mode":"function","duration":2,"holdSeconds":0.5,"eye":["-70+35*t","95-20*t","-80+25*t"],"target":[0,0,0]}'
$video = Join-Path $run 'output/flythrough.mp4'
$raw = & $exe record --map $Map --out $video --camera-path $plan --fps 8 --width 640 --height 360 2>(Join-Path $run 'record.log')
if ($LASTEXITCODE) { throw "Record failed: $run" }
$result = $raw | ConvertFrom-Json
$streams = (& ffprobe -v error -show_streams -of json $video | ConvertFrom-Json).streams
$v = $streams[0]
if ($LASTEXITCODE -or $streams.Count -ne 1 -or $v.codec_name -ne 'h264' -or $v.pix_fmt -ne 'yuv420p' -or $v.width -ne 640 -or $v.height -ne 360 -or
    $v.avg_frame_rate -ne '8/1' -or [int]$v.nb_frames -ne 20 -or $result.frames -ne 20 -or $result.duration -ne 2.5 -or
    $result.firstCamera.eye.x -ne -70 -or $result.lastCamera.eye.x -ne 0 -or $result.lastCamera.eye.y -ne 55 -or
    (Get-FileHash -LiteralPath $video).Hash -ne $result.sha256) { throw 'Video metadata or camera differs.' }
$hashes = @(& ffmpeg -v error -i $video -f framemd5 - | Where-Object { $_ -notmatch '^#' } | ForEach-Object { ($_ -split ',')[-1].Trim() })
if ($LASTEXITCODE -or $hashes.Count -ne 20 -or $hashes[0] -eq $hashes[-1]) { throw 'Decoded frames do not show a changing image.' }
if (Compare-Object $before @(Snapshot)) { throw 'Source map changed.' }
[pscustomobject]@{ ok=$true; path=$video; frames=$result.frames; duration=$result.duration; sourceHashesUnchanged=$true } | ConvertTo-Json
