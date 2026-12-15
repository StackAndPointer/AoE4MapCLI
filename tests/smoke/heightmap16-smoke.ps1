param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/import-heightmap16.json'
$image = Join-Path $repoRoot 'samples/plans/height-steps16.png'
if (!(Test-Path -LiteralPath $image)) { throw 'Missing height-steps16.png fixture' }
$run = Join-Path $repoRoot ('artifacts/heightmap16-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Host([string[]] $Arguments) {
    $result = & $exe @Arguments
    if ($LASTEXITCODE) { throw "BridgeHost command $($Arguments[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
if (!$Map) {
    $Map = Join-Path $run 'fixture/smoke.scenario'
    Invoke-Host @('new-fixture', '--with-starts', '--out', $Map) | Out-Null
}
$Map = (Resolve-Path -LiteralPath $Map).Path
$sourceDir = Split-Path -Parent $Map
$out = Join-Path (Join-Path $run 'edited') (Split-Path -Leaf $Map)
function Get-Snapshot {
    Get-ChildItem -LiteralPath $sourceDir -Recurse -File | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path + ' ' + $_.Hash }
}
$beforeHashes = @(Get-Snapshot)
$validated = Invoke-Host @('plan-validate', '--plan', $plan)
if ($validated.operations -ne 1) { throw 'Unexpected height plan operation count' }
$dry = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 1) { throw 'Unexpected dry-run result' }
$change = $dry.changes[0]
if ($change.op -ne 'importHeightMap' -or $change.width -ne 129 -or $change.height -ne 129 -or $change.bitsPerPixel -ne 16 -or
    $change.mode -ne 'absolute' -or $change.minHeight -ne 0 -or $change.maxHeight -ne 100 -or $change.before.Count -ne 25) {
    throw 'Unexpected height-map preview metadata'
}
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Dry run changed source bundle' }
if (Test-Path -LiteralPath (Split-Path -Parent $out)) { throw 'Dry run created output directory' }
$applied = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--out', $out)
if (!$applied.ok) { throw 'Height map apply failed' }
$after = Invoke-Host @('sample-heights','--map',$out,'--at=-48,0;-16,0;16,0;48,0')
$expectedGray = @(10000,30000,30100,50000)
if ($after.samples.Count -ne $expectedGray.Count) { throw 'Unexpected sample count' }
for ($i=0; $i -lt $expectedGray.Count; $i++) {
    $expected = 100.0 * $expectedGray[$i] / 65535.0
    if ([Math]::Abs($after.samples[$i].height - $expected) -gt .02) {
        throw "Gray16 point $i expected $expected, got $($after.samples[$i].height)"
    }
}
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Apply changed source bundle' }
[pscustomobject]@{path=$out; bitsPerPixel=16; samples=$after.samples; sourceHashesUnchanged=$true} | ConvertTo-Json -Depth 5
