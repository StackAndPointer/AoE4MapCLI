#requires -Version 7.0
param([Parameter(Mandatory)][string] $Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$name = "AoE4MapCLI-v$Version-win-x64.zip"
$zip = Join-Path $root "artifacts/deploy/$name"
$hash = (Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
if ((Get-Content -LiteralPath "$zip.sha256" -Raw).Trim() -cne "$hash  $name") { throw 'Invalid ZIP checksum' }
$run = Join-Path $root "artifacts/release-test-$([guid]::NewGuid().ToString('N'))"
Expand-Archive -LiteralPath $zip -DestinationPath $run
$exe = Join-Path $run 'AoE4MapCLI.BridgeHost.exe'
$binary = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($exe))
if ($binary -match '[A-Za-z]:[\\/][^\x00]+\.pdb') { throw 'Binary embeds an absolute PDB path' }
$expected = @(
    'AoE4MapCLI.BridgeHost.exe', 'AoE4MapCLI.LICENSE.txt', 'SKILL.md', 'skills/aoe4-map-camera/SKILL.md'
    foreach ($file in 'SKILL.md','agents/openai.yaml','references/reel.json','references/productions.md',
                      'references/post.md','scripts/reel.py','scripts/conform.py','scripts/verify.py') {
        "skills/aoe4-battle-film/$file"
    }
)
$actual = Get-ChildItem -LiteralPath $run -File -Recurse | ForEach-Object {
    [IO.Path]::GetRelativePath($run, $_.FullName).Replace('\','/')
}
if (Compare-Object $expected $actual -CaseSensitive) { throw "Unexpected release contents: $actual" }
foreach ($file in $expected) {
    $source = switch ($file) {
        'SKILL.md' { 'skills/aoe4-map-cli/SKILL.md' }
        'AoE4MapCLI.LICENSE.txt' { 'LICENSE' }
        'AoE4MapCLI.BridgeHost.exe' { "artifacts/deploy/net472/$file" }
        default { $file }
    }
    if ((Get-FileHash "$root/$source").Hash -ne (Get-FileHash "$run/$file").Hash) { throw "Mismatch: $file" }
}
if ((& $exe --version) -cne $Version -or $LASTEXITCODE) { throw 'Binary version differs from tag' }
if ((& $exe --help | Out-String) -notmatch 'plan-validate' -or $LASTEXITCODE) { throw 'Help failed' }

function Test-Plan([string]$Path) {
    $plan = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if ($plan.mode) {
        $result = & $exe camera-path-validate --camera-path $Path --fps 30 | ConvertFrom-Json
        if ($LASTEXITCODE -or !$result.ok -or $result.frames -lt 2) { throw "Invalid camera: $Path" }
    } else {
        $result = & $exe plan-validate --plan $Path | ConvertFrom-Json
        if ($LASTEXITCODE -or !$result.ok -or $result.operations -ne $plan.operations.Count) { throw "Invalid plan: $Path" }
    }
}
$samples = Get-ChildItem "$root/samples/plans" -Filter '*.json'
if ($samples.Count -lt 42) { throw 'Missing sample plans' }
foreach ($file in $samples) { Test-Plan $file.FullName }
$count = 0
foreach ($skill in 'SKILL.md','skills/aoe4-map-camera/SKILL.md') {
    $recipes = [regex]::Matches((Get-Content -Raw "$run/$skill"), '(?ms)^~~~json\r?\n(.*?)^~~~\r?$')
    if ($recipes.Count -lt 3) { throw "Missing examples in $skill" }
    foreach ($recipe in $recipes) {
        $count++
        $path = "$run/example-$count.json"
        $recipe.Groups[1].Value | Set-Content -LiteralPath $path -Encoding utf8
        Test-Plan $path
    }
}
if ($count -lt 18) { throw 'Incomplete Skill recipes' }
'{"schemaVersion":1,"operations":[]}' | Set-Content "$run/invalid.json"
& $exe plan-validate --plan "$run/invalid.json" 2> "$run/invalid.log"
if ($LASTEXITCODE -ne 1) { throw 'Accepted empty edit plan' }
& $exe probe 2> "$run/probe.log"
if ($LASTEXITCODE -ne 1 -or (Get-Content "$run/probe.log" -Raw) -notmatch 'Missing: EssenceEditor.exe') {
    throw 'Unexpected behavior without the game installation'
}
Write-Host "Verified $name ($hash): $($expected.Count) files, $($samples.Count) samples, $count Skill examples."
# GitHub Actions propagates the exit code of the last native command.
exit 0
