param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$bundle = Split-Path -Parent $Map
$run = Join-Path $repoRoot ('artifacts/wall-spline-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot { Get-ChildItem -LiteralPath $bundle -Recurse -File -Force | Get-FileHash | ForEach-Object { $_.Path + ' ' + $_.Hash } }
function Invoke-Bridge([string[]] $Arguments) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $raw = & $exe @Arguments 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Arguments[0]) failed; see $log" }
    $raw | ConvertFrom-Json
}
$before = @(Snapshot)
$plan = Join-Path $repoRoot 'samples/plans/place-continuous-wall.json'
$out = Join-Path $run ('wall/' + (Split-Path -Leaf $Map))
$preview = Invoke-Bridge @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$preview.ok -or !$preview.dryRun) { throw 'Wall dry-run failed.' }
$save = Invoke-Bridge @('apply','--map',$Map,'--plan',$plan,'--out',$out)
$info = Invoke-Bridge @('inspect-wall-splines','--map',$out,'--query','city_walls')
$entities = Invoke-Bridge @('inspect-entities','--map',$out,'--query','city_walls')
$wall = $info.walls[0]
if ($info.total -ne 1 -or $entities.total -ne 0 -or $wall.name -cne 'North Wall' -or $wall.blueprint -cne 'building_defense_wall_chi' -or
    $wall.nativePlayerId -ne 1000 -or $wall.points.Count -ne 4 -or ($wall.points.x -join ',') -ne '-37,15,33,33' -or ($wall.points.z -join ',') -ne '-18,-18,0,24') {
    throw 'Expected one native wall spline with four control points and no independent wall entities.'
}
$badPlan = Join-Path $run 'invalid.json'
'{"schemaVersion":1,"operations":[{"op":"addWallSpline","name":"Duplicate Points","layer":"city_walls","blueprint":"building_defense_wall_chi","owner":1,"points":[{"x":0,"z":0},{"x":0,"z":0}]}]}' | Set-Content -LiteralPath $badPlan -Encoding utf8
& $exe plan-validate --plan $badPlan 2>(Join-Path $run 'invalid.log') | Out-Null
if (!$LASTEXITCODE) { throw 'Accepted coincident wall control points.' }
$camera = @('--width','1000','--height','650','--eye=10,68,-35','--target=0,0,0')
$baseline = Invoke-Bridge (@('screenshot','--map',$Map,'--out',(Join-Path $run 'before/wall.png')) + $camera)
$render = Invoke-Bridge (@('screenshot','--map',$out,'--out',(Join-Path $run 'after/wall.png')) + $camera)
if ($baseline.sha256 -eq $render.sha256 -or $render.origin -ne 'native-scenario-viewport') { throw 'Wall did not change native screenshot.' }
if (Compare-Object $before @(Snapshot)) { throw 'Source bundle changed.' }
[pscustomobject]@{ok=$true;path=$save.path;wall=$wall;screenshot=$render.path;sourceHashesUnchanged=$true} | ConvertTo-Json -Depth 6
