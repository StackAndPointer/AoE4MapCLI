param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$config = Get-Content "$repoRoot/samples/plans/editor-settings.json" -Raw | ConvertFrom-Json
$config.operations += (Get-Content "$repoRoot/samples/plans/dusk.json" -Raw | ConvertFrom-Json).operations
Reject-Operation @{op='setScenario';properties=@{FileName='unexpected'}}
Reject-Operation @{op='setPlayer';playerId=0;properties=@{Status='Open'}}
$config.operations += @{op='setLayer';layer='valley_props';properties=@{Description='Birch grove';LayerSetTags='spring';IsNodeLocked=$true}}
$config | ConvertTo-Json -Depth 9 | Set-Content "$run/settings.json" -Encoding utf8
$preview = Invoke-Editor apply --map $Map --plan "$run/settings.json" --dry-run
if ($preview.changes.Count -ne 7) { throw 'Missing settings preview.' }
Invoke-Editor apply --map $Map --plan "$run/settings.json" --out $saved | Out-Null
$actual = Invoke-Editor inspect-settings --map $saved
$layer = ($actual.layers | Where-Object layer -eq 'valley_props').properties
if (!$layer.IsNodeLocked -or $layer.LayerSetTags -ne 'spring' -or $layer.Description -ne 'Birch grove' -or
    $actual.players[1].properties.AIDifficulty -ne 'Hard' -or $actual.scenario.Name -ne 'Birch Valley' -or
    $actual.waterTiles[0].properties.DeepWaterColour -ne '#235C8A' -or !$actual.terrain.CompositeMinHeightEnabled -or
    $actual.states[0].properties.SunLightAngle -ne 16 -or $actual.states[0].properties.TimeOfDayProp -ne 'Dusk') {
    throw 'Incorrect settings after reopen.'
}
$unlock = @{op='setLayer';layer='valley_props';properties=@{IsNodeLocked=$false}}
@{schemaVersion=1;operations=@($unlock)} | ConvertTo-Json -Depth 6 | Set-Content "$run/unlock.json" -Encoding utf8
$dest = Join-Path "$run/unlocked" (Split-Path -Leaf $Map)
$result = Invoke-Editor apply --map $saved --plan "$run/unlock.json" --out $dest
if (($result.summary.layerDetails | Where-Object name -eq 'valley_props').locked) { throw 'Layer still locked.' }
CheckSource
@{path=$dest;settings=$actual.scenario.Name} | ConvertTo-Json
