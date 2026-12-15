param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plans = Join-Path $repoRoot 'samples/plans'
$create = Get-Content "$plans/road-spline.json" -Raw | ConvertFrom-Json
$create.operations += (Get-Content "$plans/place-continuous-wall.json" -Raw | ConvertFrom-Json).operations
$create | ConvertTo-Json -Depth 12 | Set-Content "$run/create.json" -Encoding utf8
$plan = "$plans/edit-splines.json"
$bad = (Get-Content $plan -Raw | ConvertFrom-Json).operations[0]
$bad.properties.Width = 0
Reject-Operation $bad
$built = Join-Path "$run/created" (Split-Path -Leaf $Map)
Invoke-Editor apply --map $Map --plan "$run/create.json" --out $built | Out-Null
$preview = Invoke-Editor apply --map $built --plan $plan --dry-run
if ($preview.changes[0].points.Count -ne 5) { throw 'Missing road preview.' }
Invoke-Editor apply --map $built --plan $plan --out $saved | Out-Null
$road = (Invoke-Editor inspect-road-splines --map $saved --query native_roads).roads[0]
$wall = (Invoke-Editor inspect-wall-splines --map $saved --query city_walls).walls[0]
if ($road.positionSplineMode -ne 'CatRom' -or $road.points.Count -ne 5 -or $road.width -ne 6 -or
    $wall.points.Count -ne 3 -or $wall.points[2].z -ne 6) { throw 'Incorrect native spline after reopen.' }
$delete = @{schemaVersion=1;operations=@(
    @{op='deleteSpline';kind='wall';layer='city_walls';name='North Wall'},
    @{op='deleteSpline';kind='road';layer='native_roads';name='North track'}
)}
$delete | ConvertTo-Json -Depth 6 | Set-Content "$run/delete.json" -Encoding utf8
$clean = Join-Path "$run/deleted" (Split-Path -Leaf $Map)
Invoke-Editor apply --map $saved --plan "$run/delete.json" --out $clean | Out-Null
CheckSource
@{path=$saved;deleted=$clean} | ConvertTo-Json
