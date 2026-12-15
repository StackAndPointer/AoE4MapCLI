# Dot-source from a smoke test. The caller starts PowerShell in the game directory.
$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$game = (Get-Location -PSProvider FileSystem).ProviderPath
$exe = Join-Path $game 'AoE4MapCLI.BridgeHost.exe'
if (!(Test-Path -LiteralPath (Join-Path $game 'Essence.Editor.Bridge.dll') -PathType Leaf) -or
    !(Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'Open PowerShell in the Age of Empires IV installation directory and run build-deploy.ps1 before running smoke tests.'
}
