param([Parameter(Mandatory)][string]$Map)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map=(Resolve-Path -LiteralPath $Map).Path
$run=Join-Path $repoRoot ('artifacts/start-lifecycle-smoke-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$name=Split-Path -Leaf $Map
function Invoke-Cli([string[]]$Command) {
    $raw=& $exe @Command 2> (Join-Path $run ('bridge-'+[guid]::NewGuid()+'.log'))
    if($LASTEXITCODE){throw "BridgeHost $($Command[0]) exited $LASTEXITCODE; logs in $run"}
    $raw|ConvertFrom-Json
}
function Snapshot([string]$InputMap) {
    Get-ChildItem -LiteralPath (Split-Path -Parent $InputMap) -Recurse -Force -File |
        Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Path+' '+$_.Hash }
}
function Plan([string]$Label,[array]$Ops) {
    $file=Join-Path $run "$Label.json"
    @{schemaVersion=1;operations=$Ops}|ConvertTo-Json -Depth 6|Set-Content -LiteralPath $file -Encoding utf8
    $file
}
function Stage([string]$InputMap,[string]$Label,[array]$Ops) {
    $output=Join-Path $run "$Label/$name"
    $plan=Plan $Label $Ops
    $before=@(Snapshot $InputMap)
    $validated=Invoke-Cli @('plan-validate','--plan',$plan)
    $preview=Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--dry-run')
    if($validated.operations -ne $Ops.Count -or !$preview.dryRun -or $preview.changes.Count -ne $Ops.Count -or
       (Compare-Object $before @(Snapshot $InputMap)) -or (Test-Path -LiteralPath (Split-Path -Parent $output))){throw "Unexpected $Label preview"}
    for($i=0;$i -lt $Ops.Count;$i++){if($preview.changes[$i].op -cne $Ops[$i].op){throw "Incorrect $Label preview operation"}}
    Invoke-Cli @('apply','--map',$InputMap,'--plan',$plan,'--out',$output)|Out-Null
    if(Compare-Object $before @(Snapshot $InputMap)){throw "$Label edited source"}
    $output
}
function Assert-Player2($Report) {
    $p2=@($Report.playerStarts|Where-Object playerId -eq 2)
    if($p2.Count -ne 1 -or $p2[0].position.x -ne $initialP2.x -or $p2[0].position.y -ne $initialP2.y -or
        $p2[0].position.z -ne $initialP2.z){throw 'Other player start changed'}
}
$source=@(Snapshot $Map)
$initial=Invoke-Cli @('inspect','--map',$Map)
$initialP2=($initial.playerStarts|Where-Object playerId -eq 2).position
if(@($initial.playerStarts).Count -ne 2){throw 'Expected two initial player starts'}
$deleted=Stage $Map 'deleted' @(@{op='deletePlayerStart';playerId=1})
$afterDelete=Invoke-Cli @('inspect','--map',$deleted)
if($afterDelete.playerSlots -ne $initial.playerSlots -or @($afterDelete.playerStarts).Count -ne 1 -or
    @($afterDelete.players|Where-Object playerId -eq 1000).Count -ne 1){throw 'Marker deletion modified player slots or start count'}
Assert-Player2 $afterDelete
$created=Stage $deleted 'created' @(@{op='addLayer';name='custom_starts'},@{op='createPlayerStart';playerId=1;layer='custom_starts';x=-18.25;z=7.5})
$afterCreate=Invoke-Cli @('inspect','--map',$created)
Assert-Player2 $afterCreate
$p1=@($afterCreate.playerStarts|Where-Object playerId -eq 1)
if($p1.Count -ne 1 -or $p1[0].position.x -ne -18.25 -or $p1[0].position.z -ne 7.5){throw 'New marker coordinates differ'}
$entity=Invoke-Cli @('inspect-entities','--map',$created,'--query','custom_starts')
$e=$entity.entities[0]
if($entity.total -ne 1 -or $e.layer -ne 'custom_starts' -or $e.nativePlayerId -ne 1000 -or
    $e.blueprint -ne 'starting_position_shared_territory'){throw 'Incorrect saved marker blueprint, layer or owner'}
foreach($bad in @(
    @{label='duplicate';map=$created;ops=@(@{op='createPlayerStart';playerId=1;layer='custom_starts';x=1;z=3});expected='already has a supported start marker'},
    @{label='missing';map=$deleted;ops=@(@{op='deletePlayerStart';playerId=1});expected='needs exactly one supported start marker'},
    @{label='conflict';map=$Map;ops=@(@{op='deletePlayerStart';playerId=1},@{op='setPlayerStart';playerId=1;x=1;z=3});expected='Conflicting playerStart'})) {
    $negative=Plan $bad.label $bad.ops
    $err=Join-Path $run ($bad.label+'.log')
    & $exe apply --map $bad.map --plan $negative --dry-run 2>$err | Out-Null
    if($LASTEXITCODE -ne 1 -or (Get-Content -Raw -LiteralPath $err) -notmatch $bad.expected){throw "Expected rejection: $($bad.label)"}
}
if(Compare-Object $source @(Snapshot $Map)){throw 'Original source was modified'}
[pscustomobject]@{path=$created;deletedCount=$afterDelete.playerStarts.Count;createdCount=$afterCreate.playerStarts.Count;unchangedSlots=$true;unchangedOtherStart=$true;rejectedCases=3;sourceHashesUnchanged=$true}|ConvertTo-Json
