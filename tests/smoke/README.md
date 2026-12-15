# Smoke tests

## Offline release checks

Run in PowerShell 7 from the repository root on Windows with a .NET SDK and the .NET Framework 4.7.2 targeting pack:

```powershell
./build-deploy.ps1 -PackageOnly -Version 1.0.0
./tests/release.ps1 -Version 1.0.0
```

The [release test](../release.ps1) extracts the ZIP, checks the checksum, allowlist and file hashes, and runs the packaged executable. It checks the version, help, sample plans, embedded Skill recipes, rejection of an empty plan and missing editor diagnostics. No game files or installation paths are needed.

## Installed editor checks

Start at the repository root. Use a dedicated test installation or review existing CLI and Skill files before deployment. Close the editor before viewport tests.

```powershell
$repo = $PWD.Path
$game = Read-Host 'Age of Empires IV installation directory'
Push-Location -LiteralPath $game
try {
    & "$repo/build-deploy.ps1"
    & "$repo/tests/smoke/run.ps1"
    # Optional full suite:
    # & "$repo/tests/smoke/run.ps1" -All -Jobs 4
} finally {
    Pop-Location
}
```

The deployment script builds the EXE, installs it and the Skills, runs `probe` and creates a ZIP. Tests use the deployed executable from the current game directory. They do not rebuild or accept an installation path. Generated maps and logs stay in the ignored `artifacts/` directory.

The default suite checks map recipes, camera paths and a new scenario round trip. `-All` creates separate fixtures for the remaining tests. Recording is included when FFmpeg and ffprobe are available.

- `-Jobs` accepts 1-16, default 1. Start with 2-4 according to memory and disk load. Each parallel test uses a separate PowerShell process. Do not redeploy during a run.
- The runner passes a producer's JSON `path` to the next test as `-Map` or `-RiverMap`. Base maps feed team and height checks. Entity maps feed layer tests. River maps feed banks, fords, flow, masks, minimap and screenshot tests.
- The editor sequence is sculpt, canvas, objects, editor settings, painter and canvas transfer. It ends with native validation, seven exports and five imports. Separate cases cover the wizard, path edits, entity properties and overlapping brushes.
- Failed prerequisites skip dependent tests. Independent cases continue. A failure or dependency skip fails the run. Per-test stderr is under `artifacts/smoke-run-<id>/`.

## Optional checks

Run the following scripts separately from the game directory. None of the build scripts uploads or installs a mod.

| Script | Requirements and checks |
|---|---|
| [Film](battle-film-smoke.ps1) | Python 3.11+, FFmpeg and ffprobe. Compiles draft and final paths, then uses synthetic footage to check offsets, ambiguous cuts, audio/video properties, Unicode paths and invalid subtitles. No cloud narration needed. |
| [Crafted Map](crafted-build-smoke.ps1) | `-Project PROJECT.aoe4mod -Map MAP.scenario`. Use a dedicated wizard project and a full Multiplayer bundle. Checks the burn log and SGA. `-RenderMinimap` also checks the generated TGA, cached texture and archive entry. |
| [River controls](river-game-controls-smoke.ps1) | Same arguments, with the 128x128 Multiplayer output of the [ford test](ford-e2e-smoke.ps1). Moves starts, places a bridge, deposit and road, and checks readback, source hashes and build output. |
| [Lake](lake-game-build-smoke.ps1) | `-Project PROJECT.aoe4mod`. Creates a Multiplayer lake with two starts. `-GentleShore` separates the terrain and start edits and checks dry, flat 14x14 areas. |
| [Native save diagnostic](native-save-diagnostic.ps1) | Separate large-map stress test. A native save can exit without a managed exception. Check the trace and destination. |

See [runtime checks](../../docs/runtime-verification.md) for interpretation. Game menus and matches require separate testing.
