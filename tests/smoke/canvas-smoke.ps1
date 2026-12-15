param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/paint-canvases.json'
$bad = (Get-Content $plan -Raw | ConvertFrom-Json).operations[0]
$bad.height = 300
Reject-Operation $bad
$preview = Invoke-Editor apply --map $Map --plan $plan --dry-run
if ($preview.changes.Count -ne 5) { throw 'Incomplete canvas preview.' }
CheckSource
Invoke-Editor apply --map $Map --plan $plan --out $saved | Out-Null
$sample = (Invoke-Editor sample-canvas --map $saved --query grass '--at=13,-12;26,-7').samples
foreach ($point in $sample) {
    if ($point.value -ne 'flower_daisy' -or $point.height -ne 160 -or $point.state -ne 'Normal') { throw 'Grass brush did not persist.' }
}
CheckSource
@{path=$saved;grass=$sample} | ConvertTo-Json -Depth 4
