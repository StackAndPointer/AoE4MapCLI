param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$run = Join-Path $repoRoot ('artifacts/smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Invoke-MapHost([string[]] $Command) {
    $result = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost failed ($LASTEXITCODE): $($Command[0]). See $run and the host trace." }
    $result | ConvertFrom-Json
}
function Get-Snapshot([string] $Directory) {
    Get-ChildItem -LiteralPath $Directory -Recurse -File | Sort-Object FullName | ForEach-Object {
        $_.FullName + ' ' + (Get-FileHash -LiteralPath $_.FullName).Hash
    }
}
if (!$Map) {
    $Map = Join-Path $run 'fixture/smoke.scenario'
    Invoke-MapHost @('new-fixture', '--out', $Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$source = Split-Path -Parent $Map
$before = Get-Snapshot $source
$inputSummary = Invoke-MapHost @('inspect', '--map', $Map)
$copy = Join-Path (Join-Path $run 'roundtrip') (Split-Path -Leaf $Map)
Invoke-MapHost @('roundtrip', '--map', $Map, '--out', $copy) | Out-Null
$outputSummary = Invoke-MapHost @('inspect', '--map', $copy)
$after = Get-Snapshot $source
if (Compare-Object @($before) @($after)) { throw 'Source bundle changed.' }
foreach ($name in 'scenarioType','width','height','cellSize','layers','playerSlots') {
    if ((ConvertTo-Json -Compress -InputObject $inputSummary.$name) -ne (ConvertTo-Json -Compress -InputObject $outputSummary.$name)) {
        throw "Map summary changed: $name"
    }
}
$outputSummary | ConvertTo-Json -Depth 8
