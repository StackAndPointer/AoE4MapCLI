param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$target = @{layer='settlement';blueprint='unit_villager_1_eng';owner=1;x=12;z=-10}
$place = $target + @{op='placeEntity';y=2;yawDegrees=90;properties=@{Scale=1.3;DisplayName='artisan'}}
$modify = @{op='editEntity';target=$target;owner=2;properties=@{Scale=1.1;Comment='east'}}
@{schemaVersion=1;operations=@(@{op='addLayer';name='settlement'},$place)} |
    ConvertTo-Json -Depth 8 | Set-Content "$run/create.json" -Encoding utf8
@{schemaVersion=1;operations=@($modify)} | ConvertTo-Json -Depth 8 | Set-Content "$run/edit.json" -Encoding utf8
$temp = Join-Path "$run/created" (Split-Path -Leaf $Map)
Invoke-Editor apply --map $Map --plan "$run/create.json" --out $temp | Out-Null
Invoke-Editor apply --map $temp --plan "$run/edit.json" --out $saved | Out-Null
$result = (Invoke-Editor inspect-entities --map $saved --query settlement).entities[0]
if ($result.nativePlayerId -ne 1001 -or $result.properties.Scale -ne 1.1 -or $result.properties.DisplayName -ne 'artisan' -or
    $result.properties.Comment -ne 'east' -or [Math]::Abs($result.orientation[0]) -gt .001 -or $result.position.y -ne 2) {
    throw 'Entity transform, name or owner mismatch.'
}
CheckSource
@{path=$saved;owner=$result.nativePlayerId} | ConvertTo-Json
