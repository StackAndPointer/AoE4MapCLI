#requires -Version 7.0
param(
    [switch] $PackageOnly,
    [ValidatePattern('^(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){1,2}$')]
    [string] $Version
)
$ErrorActionPreference = 'Stop'
$game = (Get-Location -PSProvider FileSystem).ProviderPath
if (!$PackageOnly) {
    foreach ($name in 'EssenceEditor.exe', 'Essence.Editor.Core.dll', 'Essence.Editor.Bridge.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $game $name) -PathType Leaf)) {
            throw "Run from the game installation directory or use -PackageOnly. Missing: $name ($game)"
        }
    }
}

$project = Join-Path $PSScriptRoot 'src/AoE4MapCLI.BridgeHost/AoE4MapCLI.BridgeHost.csproj'
$output = Join-Path $PSScriptRoot 'artifacts/deploy/net472'
$buildOptions = @()
if ($Version) { $buildOptions += "-p:Version=$Version" }
dotnet build $project -c Release -o $output @buildOptions
if ($LASTEXITCODE -ne 0) { throw "BridgeHost build failed ($LASTEXITCODE)." }

# Use the same explicit file list for installation and ZIP; exclude Python caches and media.
$name = 'AoE4MapCLI.BridgeHost.exe'
$sourceExe = Join-Path $output $name
$files = [ordered]@{
    $name = $sourceExe
    'AoE4MapCLI.LICENSE.txt' = Join-Path $PSScriptRoot 'LICENSE'
    'SKILL.md' = Join-Path $PSScriptRoot 'skills/aoe4-map-cli/SKILL.md'
}
$bundledSkills = [ordered]@{
    'aoe4-map-camera' = @('SKILL.md')
    'aoe4-battle-film' = @(
        'SKILL.md', 'agents/openai.yaml',
        'references/reel.json', 'references/productions.md', 'references/post.md',
        'scripts/reel.py', 'scripts/conform.py', 'scripts/verify.py'
    )
}
$config = "$sourceExe.config"
if (Test-Path -LiteralPath $config -PathType Leaf) {
    # The current startup-only CLR declaration is optional. Do not silently discard future runtime settings.
    [xml]$xml = Get-Content -LiteralPath $config -Raw
    if ($xml.SelectNodes('/configuration/*[not(self::startup)] | /configuration/startup/*[not(self::supportedRuntime)]').Count) {
        throw 'The generated EXE configuration contains runtime settings; review before shipping an EXE-only package.'
    }
}
foreach ($id in $bundledSkills.Keys) {
    foreach ($file in $bundledSkills[$id]) {
        $relative = "skills/$id/$file"
        $files[$relative] = Join-Path $PSScriptRoot $relative
    }
}
foreach ($source in $files.Values) {
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing package file: $source" }
}
if (!$PackageOnly) {
    $installedSkill = Join-Path $game 'SKILL.md'
    if ((Test-Path -LiteralPath $installedSkill -PathType Leaf) -and
        (Get-Content -LiteralPath $installedSkill -Raw) -notmatch '(?m)^name: aoe4-map-cli\s*$') {
        throw "An unrelated SKILL.md already exists in the game directory: $installedSkill"
    }
    foreach ($id in $bundledSkills.Keys) {
        $dir = Join-Path $game "skills/$id"
        $entry = Join-Path $dir 'SKILL.md'
        if ((Test-Path -LiteralPath $dir) -and
            (!(Test-Path -LiteralPath $entry -PathType Leaf) -or
             [string](Get-Content -LiteralPath $entry -Raw) -notmatch "(?m)^name: $id\s*$")) {
            throw "An unrelated skill directory already exists: $dir"
        }
    }
    foreach ($file in $files.GetEnumerator()) {
        $target = Join-Path $game $file.Key
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
        Copy-Item -LiteralPath $file.Value -Destination $target -Force
    }
    $exe = Join-Path $game $name
    Write-Host "Deployed $exe, SKILL.md and $($bundledSkills.Keys -join ', ')"
    & $exe probe
    if ($LASTEXITCODE -ne 0) { throw "Deployed BridgeHost probe failed ($LASTEXITCODE)." }
}
$archive = if ($Version) { "AoE4MapCLI-v$Version-win-x64.zip" } else { 'AoE4MapCLI-release.zip' }
$zip = Join-Path $PSScriptRoot "artifacts/deploy/$archive"
$temp = "$zip.$([guid]::NewGuid().ToString('N')).tmp"
try {
    $package = [IO.Compression.ZipFile]::Open($temp, 'Create')
    try {
        foreach ($file in $files.GetEnumerator()) {
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($package, $file.Value, $file.Key)
        }
    } finally { $package.Dispose() }
    Move-Item -LiteralPath $temp -Destination $zip -Force
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $archive" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
Write-Host "Packaged $zip"
