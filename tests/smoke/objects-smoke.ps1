param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/scene-objects.json'
$edits = Join-Path $repoRoot 'samples/plans/edit-objects.json'
$bad = (Get-Content -Raw $plan | ConvertFrom-Json).operations[2]
$bad.scale = @(1,0)
Reject-Operation $bad
Reject-Operation @{op='addObject';kind='Light';layer='props';name='bad';x=1}
$copyTree = @{op='copyObject';layer='valley_props';name='birch';newName='birch_2'}
$removeTree = @{op='deleteObject';layer='valley_props';name='birch'}
Reject-Operation @($copyTree,$removeTree)
Reject-Operation @($removeTree,$copyTree)
$asset = (Invoke-Editor list-assets --map $Map --query Visual:birch_med_wild.rgm).assets
if ($asset.id -notcontains (Get-Content -Raw $plan | ConvertFrom-Json).operations[1].asset) { throw 'Missing visual in catalog.' }
$preview = Invoke-Editor apply --map $Map --plan $plan --dry-run
if ($preview.changes.Count -ne 7) { throw 'Missing object preview.' }
Invoke-Editor apply --map $Map --plan $plan --out $saved | Out-Null
$dest = Join-Path "$run/modified" (Split-Path -Leaf $Map)
Invoke-Editor apply --map $saved --plan $edits --out $dest | Out-Null
$items = (Invoke-Editor inspect-objects --map $dest).objects
$copy = $items | Where-Object name -eq 'birch_east'
$worker = $items | Where-Object name -eq 'worker'
$path = $items | Where-Object name -eq 'valley_route'
if ($copy.layer -ne 'orchard' -or $copy.scale -ne 1.2 -or $worker.nativePlayerId -ne 1001 -or
    $worker.layer -ne 'orchard' -or $path.points[2][1] -ne 24 -or $items.name -contains 'track' -or
    $items.name -notcontains 'birch' -or $items.name -notcontains 'valley_lookout') { throw 'Object edit mismatch.' }
CheckSource
@{path=$dest;objects=$items.Count} | ConvertTo-Json
