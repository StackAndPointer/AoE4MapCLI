param([string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$plan = Join-Path $repoRoot 'samples/plans/import-heightmap.json'
$image = Join-Path $repoRoot 'samples/plans/height-gradient.png'
if (!(Test-Path -LiteralPath $image)) { throw 'Missing height-gradient.png fixture' }
$run = Join-Path $repoRoot ('artifacts/heightmap-smoke-' + [Guid]::NewGuid().ToString('N'))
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
$before = Invoke-Host @('sample-heights', '--map', $Map)
$validated = Invoke-Host @('plan-validate', '--plan', $plan)
if ($validated.operations -ne 1) { throw 'Unexpected height plan operation count' }
$dry = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 1) { throw 'Unexpected dry-run result' }
$change = $dry.changes[0]
if ($change.op -ne 'importHeightMap' -or $change.width -ne 129 -or $change.height -ne 129 -or $change.bitsPerPixel -ne 8 -or
    $change.mode -ne 'absolute' -or $change.minHeight -ne 10 -or $change.maxHeight -ne 70 -or $change.before.Count -ne 25) {
    throw 'Unexpected height-map preview metadata'
}
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Dry run changed source bundle' }
if (Test-Path -LiteralPath (Split-Path -Parent $out)) { throw 'Dry run created output directory' }
$applied = Invoke-Host @('apply', '--map', $Map, '--plan', $plan, '--out', $out)
if (!$applied.ok) { throw 'Height map apply failed' }
$after = Invoke-Host @('sample-heights', '--map', $out)
if ($after.samples.Count -ne 25) { throw 'Unexpected sample count after reopen' }
$heights = @($after.samples | ForEach-Object { [double]$_.height })
$min = ($heights | Measure-Object -Minimum).Minimum
$max = ($heights | Measure-Object -Maximum).Maximum
if ($min -le 10 -or $max -ge 70 -or ($max - $min) -lt 40) { throw "Imported height range looks wrong: $min .. $max" }
if (@($before.samples | Where-Object { [Math]::Abs([double]$_.height) -gt 0.001 }).Count -eq 0 -and
    @($after.samples | Where-Object { [Math]::Abs([double]$_.height) -gt 0.001 }).Count -ne 25) { throw 'Expected all reopened samples to change from flat fixture' }
if (Compare-Object $beforeHashes @(Get-Snapshot)) { throw 'Apply changed source bundle' }
[pscustomobject]@{
    path = $after.path
    samples = $after.samples.Count
    minimumSample = $min
    maximumSample = $max
    sha256 = $change.sha256
    sourceHashesUnchanged = $true
} | ConvertTo-Json -Depth 5
