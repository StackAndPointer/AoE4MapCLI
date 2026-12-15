param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'editor-common.ps1')
$report = Invoke-Editor validate-map --map $Map
if (!$report.ok -or $report.nodes -lt 39 -or !$report.validators -or $report.errors -gt $report.total -or
    $report.valid -ne ($report.errors -eq 0)) { throw 'Invalid native validation report.' }
$export = Invoke-Editor export-canvases --map $Map --out "$run/planes"
if ($export.images.Count -ne 7) { throw 'Expected seven native image exports.' }
foreach ($image in $export.images) {
    if ((Get-FileHash -LiteralPath $image.path).Hash -ne $image.sha256 -or $image.width -lt 1 -or $image.height -lt 1) {
        throw "Incorrect canvas image: $($image.canvas)"
    }
}
$ops = foreach ($name in 'colour','snow','interactivity','flow','foam') {
    @{op='importCanvas';canvas=$name;image="planes/$name.png"}
}
@{schemaVersion=1;operations=$ops} | ConvertTo-Json -Depth 8 | Set-Content "$run/import.json" -Encoding utf8
$empty = Join-Path "$run/empty" (Split-Path -Leaf $Map)
Invoke-Editor new-fixture --out $empty | Out-Null
$dry = Invoke-Editor apply --map $empty --plan "$run/import.json" --dry-run
if ($dry.changes.Count -ne 5) { throw 'Incomplete image import preview.' }
Invoke-Editor apply --map $empty --plan "$run/import.json" --out $saved | Out-Null
CheckSource
@{path=$saved;nodes=$report.nodes;errors=$report.errors;exports=$export.images.Count} | ConvertTo-Json
