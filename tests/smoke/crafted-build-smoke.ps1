param(
    [Parameter(Mandatory)][string] $Project,
    [Parameter(Mandatory)][string] $Map,
    [switch] $RenderMinimap,
    [ValidateRange(30,1800)][int] $TimeoutSeconds = 300
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$Project = (Resolve-Path -LiteralPath $Project).Path
$Map = (Resolve-Path -LiteralPath $Map).Path
if ([IO.Path]::GetExtension($Project) -ne '.aoe4mod' -or [IO.Path]::GetExtension($Map) -ne '.scenario') {
    throw 'Supply a wizard-created .aoe4mod project and a separate .scenario bundle.'
}
if (Get-Process EssenceEditor -ErrorAction SilentlyContinue) { throw 'Close the editor first; the build applet needs its own instance.' }
$projectRoot = Split-Path -Parent $Project
$mapRoot = Split-Path -Parent $Map
$inputs = @($projectRoot, $mapRoot)
function Snapshot {
    foreach ($root in $inputs) {
        Get-ChildItem -LiteralPath $root -Recurse -File -Force | Get-FileHash -Algorithm SHA256 |
            ForEach-Object { $_.Path + ' ' + $_.Hash }
    }
}
$before = @(Snapshot)
$run = Join-Path $repoRoot ('artifacts/crafted-build-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$copy = Join-Path $run 'project'
Copy-Item -LiteralPath $projectRoot -Recurse -Destination $copy
$projectCopy = Join-Path $copy (Split-Path -Leaf $Project)
if (!(Test-Path -LiteralPath (Join-Path $copy 'assets/_default.burnproj') -PathType Leaf)) {
    throw 'Expected the official wizard project layout with assets/_default.burnproj.'
}
$stage = Join-Path $copy 'assets/scenarios/aoe4mapcli_smoke'
if (Test-Path -LiteralPath $stage) { throw 'The test scenario subdirectory already exists in the project.' }
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Get-ChildItem -LiteralPath $mapRoot -Force | Copy-Item -Destination $stage -Recurse
$minimapName = [IO.Path]::GetFileNameWithoutExtension($Map) + '_mm_generated.tga'
if ($RenderMinimap) {
    $sceneCopy = Join-Path $stage (Split-Path -Leaf $Map)
    $renderOut = Join-Path $run "render/$minimapName"
    $render = & $exe export-minimap --map $sceneCopy --out $renderOut 2> (Join-Path $run 'minimap.log')
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $renderOut -PathType Leaf)) { throw "Native minimap failed; see $run" }
    $renderSummary = $render | ConvertFrom-Json
    if (!$renderSummary.ok -or $renderSummary.origin -ne 'native-editor-renderer' -or
        (Get-FileHash -LiteralPath $renderOut).Hash -ne $renderSummary.sha256) { throw "Invalid native minimap metadata; see $run" }
    Copy-Item -LiteralPath $renderOut -Destination (Join-Path $stage $minimapName) -Force
}
$burnLog = Join-Path $run 'burn.log'
$output = Join-Path $run 'package'
$cache = Join-Path $run 'cache'
$argsForEditor = @('--build_mod',('"'+$projectCopy+'"'),'--build_path',('"'+$output+'"'),
    '--intermediate_path',('"'+$cache+'"'),'--no_burn_window','--burn_log_path',('"'+$burnLog+'"'))
$proc = Start-Process -FilePath (Join-Path $game 'EssenceEditor.exe') -WorkingDirectory $game -ArgumentList $argsForEditor -PassThru
if (!$proc.WaitForExit($TimeoutSeconds*1000)) {
    $proc.Refresh()
    $title = $proc.MainWindowTitle
    Stop-Process -Id $proc.Id
    throw "Build applet timed out (window: $title); see $run"
}
$proc.Refresh()
if ($proc.ExitCode -ne 0 -or !(Test-Path -LiteralPath $burnLog -PathType Leaf)) {
    throw "Build applet failed or omitted its log (exit $($proc.ExitCode)); see $run"
}
$packages = @(Get-ChildItem -LiteralPath $output -Filter '*.sga' -Recurse -File)
if ($packages.Count -ne 1) { throw "Expected a single SGA; see $run" }
$archive = $packages[0]
$signature = [byte[]]::new(8)
$stream = $archive.OpenRead()
try {
    if ($stream.Read($signature,0,8) -ne 8 -or [Text.Encoding]::ASCII.GetString($signature) -cne '_ARCHIVE') {
        throw 'SGA header signature is invalid'
    }
} finally { $stream.Dispose() }
$leaf = Split-Path -Leaf $Map
$logged = Select-String -LiteralPath $burnLog -Pattern ('Burning .*aoe4mapcli_smoke.*'+[regex]::Escape($leaf)) -Quiet
$minimapBurned = $false
if ($RenderMinimap) {
    # The editor can exit before flushing the final log line. Check the fresh cache and
    # the NUL-terminated filename in the shipped archive, without buffering the whole SGA.
    $textureName = [IO.Path]::ChangeExtension($minimapName, '.rrtex')
    $textures = @(Get-ChildItem -LiteralPath $cache -Recurse -File -Filter $textureName | Where-Object Length -gt 0)
    $entry = [char]0 + $textureName + [char]0
    $encoding = [Text.UTF8Encoding]::new($false)
    $bytesAsText = [Text.Encoding]::GetEncoding(28591)
    $entry = $bytesAsText.GetString($encoding.GetBytes($entry))
    $buffer = [byte[]]::new(65536)
    $suffix = ''
    $stream = $archive.OpenRead()
    try {
        while (($count = $stream.Read($buffer, 0, $buffer.Length)) -gt 0) {
            $chunk = $suffix + $bytesAsText.GetString($buffer, 0, $count)
            if ($chunk.IndexOf($entry, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $minimapBurned = $textures.Count -gt 0
                break
            }
            $suffix = $chunk.Substring([Math]::Max(0, $chunk.Length - ($entry.Length - 1)))
        }
    } finally { $stream.Dispose() }
    if (!$minimapBurned) { throw "Missing native minimap texture burn evidence; see $run" }
}
if (!$logged -or (Compare-Object $before @(Snapshot))) { throw 'Missing scenario burn evidence or source input changed' }
[pscustomobject]@{path=$archive.FullName; bytes=$archive.Length; sha256=(Get-FileHash -LiteralPath $archive.FullName).Hash;
    sourceHashesUnchanged=$true; scenarioBurned=$true; minimapBurned=$minimapBurned; skirmishLaunchVerified=$false} | ConvertTo-Json
