param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plan = "$repoRoot/samples/plans/woodland.json"
$bad = (Get-Content $plan -Raw | ConvertFrom-Json).operations[2]
$bad.spacing = 0
Reject-Operation $bad
$preview = Invoke-Editor apply --map $Map --plan $plan --dry-run
CheckSource
Invoke-Editor apply --map $Map --plan $plan --out $saved | Out-Null
$items = (Invoke-Editor inspect-objects --map $saved --query birch_grove).objects
if ($items.Count -ne 39) { throw 'Scatter count mismatch.' }
foreach ($group in $preview.changes | Where-Object op -eq 'scatterObjects') {
    foreach ($example in $group.first) {
        $actual = $items | Where-Object name -eq $example.newName
        if (!$actual -or [math]::Abs($actual.position[0] - $example.position[0]) -gt 0.01 -or
            [math]::Abs($actual.position[2] - $example.position[2]) -gt 0.01) { throw 'Seeded preview differed from apply.' }
    }
}
for ($i = 0; $i -lt $items.Count; $i++) {
    for ($j = 0; $j -lt $i; $j++) {
        $a = $items[$i].position
        $b = $items[$j].position
        $limit = if ($items[$i].name -like 'shore_*' -or $items[$j].name -like 'shore_*') { 4.5 } else { 3.5 }
        if ([Math]::Pow($a[0]-$b[0],2) + [Math]::Pow($a[2]-$b[2],2) -lt $limit*$limit - 0.001) { throw 'Scatter spacing violated.' }
    }
}
$road = Invoke-Editor inspect-land-tile --map $saved '--at=0,12'
if ($road.material -notlike '*sand_pebble_beach_a') { throw 'Palette replacement changed the road.' }
CheckSource
@{path=$saved;count=$items.Count} | ConvertTo-Json
