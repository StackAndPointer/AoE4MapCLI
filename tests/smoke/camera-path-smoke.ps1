$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$rel = 'skills/aoe4-map-camera/SKILL.md'
$source = Join-Path $repoRoot $rel
$installed = Join-Path $game $rel
if ((Get-FileHash $source).Hash -ne (Get-FileHash $installed).Hash) { throw 'Installed camera Skill differs.' }
$recipes = [regex]::Matches((Get-Content -LiteralPath $installed -Raw), '(?ms)^~~~json\r?\n(.*?)^~~~\r?$')
if ($recipes.Count -ne 3) { throw 'Expected three independent recipes.' }
$run = Join-Path $repoRoot ('artifacts/camera-path-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Invoke-Validation([string]$Name,[string]$Json,[int]$Frames) {
    $plan = Join-Path $run "$Name.json"
    Set-Content -LiteralPath $plan -Encoding utf8 -Value $Json
    $raw = & $exe camera-path-validate --camera-path $plan --fps 12 2>(Join-Path $run "$Name.log")
    if ($Frames -lt 0) { if (!$LASTEXITCODE) { throw "Accepted invalid camera plan: $Name" }; return }
    if ($LASTEXITCODE) { throw "Camera plan failed: $Name ($run)" }
    $result = $raw | ConvertFrom-Json
    if (!$result.ok -or ($Frames -gt 0 -and $result.frames -ne $Frames)) { throw "Unexpected validation result: $Name" }
    $result
}
for ($i = 0; $i -lt $recipes.Count; $i++) { $null = Invoke-Validation "recipe-$i" $recipes[$i].Groups[1].Value 0 }
$kin = Invoke-Validation 'kinematic' '{"schemaVersion":1,"mode":"kinematic","holdSeconds":0.5,"keyframes":[{"eye":[10,20,10],"target":[0,0,0]},{"eye":[50,20,10],"target":[0,0,0],"speed":0,"acceleration":20}]}' 30
if ([Math]::Abs($kin.keyframeTimes[1] - 2) -gt 1e-8) { throw 'Unexpected acceleration arrival time.' }
$null = Invoke-Validation 'timed' '{"schemaVersion":1,"mode":"timed","keyframes":[{"time":0,"eye":[0,15,20],"target":[0,0,0]},{"time":1,"eye":[12,18,18],"target":[0,0,0]}]}' 12
$null = Invoke-Validation 'lazy-if' '{"schemaVersion":1,"mode":"function","duration":2,"eye":["if(t == 0, 10, 10+sin(pi*t)/t)","20 + 2^3^2/100",10],"target":[0,0,0]}' 24
$null = Invoke-Validation 'not-math' '{"schemaVersion":1,"mode":"function","duration":2,"eye":["System.IO",20,10],"target":[0,0,0]}' -1
$null = Invoke-Validation 'singularity' '{"schemaVersion":1,"mode":"function","duration":2,"eye":["1/(t-0.5)",20,10],"target":[0,0,0]}' -1
$null = Invoke-Validation 'null-suffix' '{"schemaVersion":1,"mode":"function","duration":2,"eye":["10\u0000+4",20,10],"target":[0,0,0]}' -1
$null = Invoke-Validation 'braking' '{"schemaVersion":1,"mode":"kinematic","keyframes":[{"eye":[10,20,10],"target":[0,0,0]},{"eye":[50,20,10],"target":[0,0,0],"speed":5,"acceleration":-20}]}' -1
[pscustomobject]@{ok=$true;recipes=$recipes.Count;accelerationArrival=$kin.keyframeTimes[1];negativeCases=4} | ConvertTo-Json
