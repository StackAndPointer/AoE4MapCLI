. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/editor-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$saved = Join-Path "$run/saved" (Split-Path -Leaf $Map)
function SourceHashes {
    Get-ChildItem -LiteralPath (Split-Path -Parent $Map) -Recurse -Force -File |
        Sort-Object FullName | Get-FileHash | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$sourceBefore = @(SourceHashes)
function CheckSource {
    if (Compare-Object $sourceBefore @(SourceHashes)) { throw 'Source bundle changed.' }
}
function Invoke-Editor {
    $raw = & $exe @args
    if ($LASTEXITCODE) { throw "BridgeHost $($args[0]) failed ($LASTEXITCODE)" }
    $raw | ConvertFrom-Json
}
function Reject-Operation($operation) {
    $file = Join-Path $run 'invalid.json'
    @{ schemaVersion = 1; operations = @($operation) } | ConvertTo-Json -Depth 12 | Set-Content -Encoding utf8 $file
    & $exe plan-validate --plan $file 2>$null | Out-Null
    if ($LASTEXITCODE -ne 1) { throw "Should reject $($operation.op)" }
}
