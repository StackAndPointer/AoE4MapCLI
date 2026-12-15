$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$source = Join-Path $repoRoot 'skills/aoe4-map-cli/SKILL.md'
$deployed = Join-Path $game 'SKILL.md'
if (!(Test-Path -LiteralPath $deployed -PathType Leaf) -or
    (Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $deployed).Hash) {
    throw 'Deploy the current SKILL.md together with the CLI before running this test.'
}
$skill = Get-Content -LiteralPath $deployed -Raw
if ($skill -match '\x00|\]\(\.\./') { throw 'Skill must be standalone Markdown without repository-relative links.' }
$recipes = [regex]::Matches($skill, '(?ms)^~~~json\r?\n(.*?)^~~~\r?$')
if ($recipes.Count -lt 3) { throw 'Expected standalone example JSON plans.' }
$run = Join-Path $repoRoot ('artifacts/skill-recipes-smoke-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$operations = @(
    for ($i = 0; $i -lt $recipes.Count; $i++) {
        $path = Join-Path $run "recipe-$($i+1).json"
        Set-Content -LiteralPath $path -Encoding utf8 -Value $recipes[$i].Groups[1].Value
        $result = & $exe plan-validate --plan $path
        if ($LASTEXITCODE) { throw "Skill recipe failed: $path" }
        ($result | ConvertFrom-Json).operations
    }
)
[pscustomobject]@{ validatedRecipes = $recipes.Count; operations = $operations } | ConvertTo-Json
