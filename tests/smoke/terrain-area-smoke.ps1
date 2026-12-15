param([Parameter(Mandatory)][string] $Map)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Map = (Resolve-Path -LiteralPath $Map).Path
function Invoke-MapHost([string[]] $Command) {
    $result = & $exe @Command
    if ($LASTEXITCODE) { throw "BridgeHost $($Command[0]) exited $LASTEXITCODE" }
    $result | ConvertFrom-Json
}
function Query-Area([string] $Corners, [string] $Step) {
    Invoke-MapHost @('inspect-terrain-area','--map',$Map,"--at=$Corners",'--step',$Step)
}
$dry = Query-Area '26,-4;34,4' '1'
$wet = Query-Area '-2,-32;2,-24' '3'
if ($dry.sampleCount -ne 81 -or $dry.wetSamples -ne 0 -or $dry.relief -gt 0.05 -or $dry.minLandMinusWater -lt 10) { throw 'Expected a flat, dry bank' }
if ($wet.columns -ne 3 -or $wet.rows -ne 4 -or $wet.sampleCount -ne 12 -or $wet.wetSamples -ne 12 -or $wet.maxWaterDepth -lt 5) { throw 'Expected an entirely wet riverbed with both endpoints sampled' }
$profile = Invoke-MapHost @('sample-heights','--map',$Map,'--at=0,-24;30,0')
if ($profile.samples.Count -ne 2 -or $profile.samples[0].z -ne -24 -or $profile.samples[1].x -ne 30 -or $profile.samples[1].height -le $profile.samples[0].height) { throw 'Unexpected ordered profile' }
foreach ($test in @(@{at='0,0;10,10';step='0';message='--step requires'},@{at='10,0;0,10';step='1';message='Rectangle requires'},@{at='-50,-50;50,50';step='0.25';message='exceeds 20000'})) {
    $err = & $exe inspect-terrain-area --map $Map "--at=$($test.at)" --step $test.step 2>&1
    if ($LASTEXITCODE -ne 1 -or ($err -join ' ') -notlike "*$($test.message)*") { throw "Expected error: $($test.message)" }
}
[pscustomobject]@{dryBank=$dry;wetRiverbed=$wet;sampleOrder=$profile.samples;invalidCases=3} | ConvertTo-Json -Depth 8
