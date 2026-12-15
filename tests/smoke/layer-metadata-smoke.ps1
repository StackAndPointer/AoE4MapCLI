param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
$run = Join-Path $repoRoot ('artifacts/layer-metadata-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
function Snapshot([string] $InputMap) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $InputMap) -Recurse -File -Force | Get-FileHash -Algorithm SHA256 |
        ForEach-Object { $_.Path + ' ' + $_.Hash }
}
function Invoke-Cli([string[]] $Command) {
    $log = Join-Path $run ('bridge-' + [guid]::NewGuid() + '.log')
    $raw = & $exe @Command 2>$log
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; see $log" }
    $raw | ConvertFrom-Json
}
$original = @(Snapshot $Map)
$plan = Join-Path $repoRoot 'samples/plans/layer-protection.json'
$out = Join-Path $run ('seeded/' + (Split-Path -Leaf $Map))
$dry = Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--dry-run')
if (!$dry.dryRun -or $dry.changes.Count -ne 3 -or !$dry.changes[0].locked -or $dry.changes[1].layerSetTags -cne 'winter patrol' -or
    (Test-Path -LiteralPath (Split-Path -Parent $out)) -or (Compare-Object $original @(Snapshot $Map))) { throw 'Invalid metadata dry-run' }
Invoke-Cli @('apply','--map',$Map,'--plan',$plan,'--out',$out) | Out-Null
$summary = Invoke-Cli @('inspect','--map',$out)
$locked = $summary.layerDetails | Where-Object name -ceq 'locked_editor'
$tagged = $summary.layerDetails | Where-Object name -ceq 'tagged_variant'
$draft = $summary.layerDetails | Where-Object name -ceq 'open_draft'
if (!$locked.locked -or $locked.readOnly -or $tagged.locked -or $tagged.tags -cne 'winter patrol' -or !$draft -or $draft.locked -or $draft.tags) {
    throw 'Native layer metadata did not persist'
}
$seedHash = @(Snapshot $out)
$cases = @(
    @{label='rename-locked';ops=@(@{op='renameLayer';from='locked_editor';to='other'});expected='Layer is locked or read-only'},
    @{label='delete-locked';ops=@(@{op='deleteLayer';name='locked_editor'});expected='Layer is locked or read-only'},
    @{label='write-locked';ops=@(@{op='placeEntity';blueprint='resource_pickup_gold';layer='locked_editor';owner=0;x=0;z=0});expected='Layer is locked or read-only'},
    @{label='rename-tagged';ops=@(@{op='renameLayer';from='tagged_variant';to='other'});expected='Layer has layer-set tags'},
    @{label='delete-tagged';ops=@(@{op='deleteLayer';name='tagged_variant'});expected='Layer has layer-set tags'},
    @{label='newly-locked';ops=@(@{op='addLayer';name='other';locked=$true},@{op='placeEntity';blueprint='resource_pickup_gold';layer='other';owner=0;x=0;z=0});expected='targets a newly locked layer'},
    @{label='invalid-tag';ops=@(@{op='addLayer';name='other';layerSetTags='winter  patrol'});expected='Invalid layerSetTags'}
)
foreach ($case in $cases) {
    $planPath = Join-Path $run ($case.label + '.json')
    @{schemaVersion=1;operations=$case.ops} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $planPath -Encoding utf8
    $log = Join-Path $run ($case.label + '.log')
    $invalidOut = Join-Path $run ($case.label + '/' + (Split-Path -Leaf $Map))
    & $exe apply --map $out --plan $planPath --dry-run 2>$log | Out-Null
    if ($LASTEXITCODE -ne 1 -or (Get-Content -LiteralPath $log -Raw) -notmatch $case.expected -or
        (Test-Path -LiteralPath (Split-Path -Parent $invalidOut))) { throw "Expected rejection: $($case.label); see $log" }
}
$allowed = Join-Path $run 'rename-draft.json'
@{schemaVersion=1;operations=@(@{op='renameLayer';from='open_draft';to='renamed_draft'})} | ConvertTo-Json -Depth 7 | Set-Content -LiteralPath $allowed -Encoding utf8
$control = Invoke-Cli @('apply','--map',$out,'--plan',$allowed,'--dry-run')
if (!$control.dryRun -or $control.changes[0].to -ne 'renamed_draft' -or (Compare-Object $original @(Snapshot $Map)) -or
    (Compare-Object $seedHash @(Snapshot $out))) { throw 'Unprotected control failed or input changed' }
[pscustomobject]@{path=$out;locked=$locked.locked;tags=$tagged.tags;rejected=@($cases.label);unlockedControl=$true;sourceHashesUnchanged=$true} | ConvertTo-Json -Depth 5
