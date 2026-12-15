# AoE4MapCLI

Create, edit and preview **Age of Empires IV** maps from the command line. Give the CLI a scenario bundle and a JSON edit plan. It previews the changes, saves a copy through the installed editor and reopens the result before publishing it to a new directory.

![Native CLI viewport of a wooded valley at dusk](docs/valley.jpg)

[Download a release](https://github.com/StackAndPointer/AoE4MapCLI/releases/latest) | [Build this valley](docs/scenario-editor-parity.md#build-the-valley) | [Capabilities and limits](docs/map-editing-coverage.md) | [Sample plans](samples/plans) | [Apache-2.0](LICENSE)

## Install

Use Windows x64 with **.NET Framework 4.7.2 or later**. Windows 10 22H2 and Windows 11 include a compatible Framework. The release does not require the .NET SDK, the `dotnet` command or a separate modern .NET runtime.

1. Download the `win-x64.zip` release asset and compare its SHA-256 with the `.sha256` file using `Get-FileHash`.
2. For map commands, extract the ZIP beside `EssenceEditor.exe` in the game installation. Keep subdirectories intact. Check for existing `SKILL.md` or `skills/` files before extracting. Game and editor files are not included.
3. Open PowerShell there and run:

```powershell
$cli = './AoE4MapCLI.BridgeHost.exe'
& $cli --version
& $cli --help
& $cli probe
```

`probe` checks that the installed Bridge loads. `--help`, `--version`, `plan-validate` and `camera-path-validate` also work outside the game folder. Native rendering needs a graphics session. Only video recording requires FFmpeg with `libx264`.

## Make a first edit

Run this in PowerShell 7 from the game directory. It creates a test map with two starts, assigns both players to team 1 and renders the edited copy. No repository checkout is required.

```powershell
$cli = './AoE4MapCLI.BridgeHost.exe'
$work = New-Item -ItemType Directory -Path (Join-Path $HOME "aoe4-$(New-Guid)")
$source = "$work/base/map.scenario"
$edited = "$work/teams/map.scenario"
$plan = "$work/teams.json"
@'
{
  "schemaVersion": 1,
  "operations": [
    { "op": "setPlayerTeam", "playerId": 1, "teamId": 1 },
    { "op": "setPlayerTeam", "playerId": 2, "teamId": 1 }
  ]
}
'@ | Set-Content -Encoding utf8 $plan

function Invoke-Map {
    $json = & $cli @args
    if ($LASTEXITCODE) { throw "Map command failed: $($args[0])" }
    $json | ConvertFrom-Json
}
Invoke-Map plan-validate --plan $plan
Invoke-Map new-fixture --with-starts --out $source
Invoke-Map apply --map $source --plan $plan --dry-run
Invoke-Map apply --map $source --plan $plan --out $edited
Invoke-Map inspect --map $edited
Invoke-Map validate-map --map $edited
Invoke-Map screenshot --map $edited --out "$work/preview/map.png"
```

**Keep each map in its own directory.** A `.scenario` file is only part of the bundle. Preserve its name, layers and sidecars. Give each output a new directory under an existing parent, outside the source bundle. Never use a drive root or the game installation as a source bundle.

Data commands emit JSON on stdout and diagnostics on stderr. Check the exit code before parsing JSON. For `validate-map`, check `valid` as well as `ok`: a successful command can report invalid content. Keep the `trace=` path and last stage when reporting failures. Remove personal paths before sharing logs.

## Find a workflow

| Task | Where to start |
|---|---|
| Write or generate a plan | [JSON Schema](docs/map-plan.schema.json), [map Skill and recipes](skills/aoe4-map-cli/SKILL.md) |
| Build terrain, a river or a lake | [Production guide](docs/map-production.md), [river and ford](samples/plans/river-and-ford.json), [lake](samples/plans/lake-and-shallows.json) |
| Paint grass, materials and water | [Canvases](samples/plans/paint-canvases.json), [overlapping brushes](samples/plans/overlap-brushes.json) |
| Place resources, buildings and starts | [Entities](samples/plans/place-entities.json), [buildings](samples/plans/place-buildings.json), [starts](samples/plans/set-starts.json) |
| Add props, squads, lights and markers | [Create](samples/plans/scene-objects.json), [copy and edit](samples/plans/edit-objects.json), [scatter](samples/plans/woodland.json) |
| Edit roads and walls | [Road](samples/plans/road-spline.json), [continuous wall](samples/plans/place-continuous-wall.json), [modify splines](samples/plans/edit-splines.json) |
| Change players, water or lighting | [Settings](samples/plans/editor-settings.json), [dusk](samples/plans/dusk.json) |
| Capture images or silent MP4 footage | [Camera Skill](skills/aoe4-map-camera/SKILL.md), [cinematic path](samples/plans/china-cinematic.json) |
| Plan shots, narration and post-production | [Film Skill](skills/aoe4-battle-film/SKILL.md) |
| Check behavior and known gaps | [Coverage](docs/map-editing-coverage.md), [runtime checks](docs/runtime-verification.md), [acceptance criteria](docs/coverage-verification.md) |

The ZIP places the map Skill at `SKILL.md` and the other two under `skills/`. All are optional for direct CLI use. Examples may depend on earlier edits, map dimensions or installed assets. Inspect your inputs before applying them.

## Build and test

Use PowerShell 7, a .NET SDK with MSBuild and the .NET Framework 4.7.2 targeting pack on Windows. Building and testing the ZIP do not require game files. From the repository root:

```powershell
./build-deploy.ps1 -PackageOnly -Version 1.0
./tests/release.ps1 -Version 1.0
```

To deploy and test against the installed editor, follow the [smoke test guide](tests/smoke/README.md). The CLI binds to the editor at runtime. It does not rebuild the editor, launch the game or distribute game assemblies.

Only pushed version tags in the form `vMAJOR.MINOR` or `vMAJOR.MINOR.PATCH` start [release CI](.github/workflows/release.yml). It builds the tagged version on Windows, tests the extracted package, then publishes the ZIP and checksum on GitHub Releases. Branch pushes and pull requests do not start the workflow.

## License

Copyright 2026 StackAndPointer and AoE4MapCLI contributors.

AoE4MapCLI's original code, documentation, sample plans and Skills are licensed under the [Apache License, Version 2.0](LICENSE). The Windows ZIP includes the license as `AoE4MapCLI.LICENSE.txt`.

AoE4MapCLI is an independent project, not an official game tool. This license does not cover Age of Empires IV, the editor, third-party assets, trademarks or game content shown in screenshots.
