# Editor workflows from the CLI

Use schema version 1 for edit plans. Commands take `--map FILE` unless they create a new map or validate an offline input. Operations such as `sculptTerrain` belong in a plan, not directly on the command line. The [coverage table](map-editing-coverage.md) distinguishes saved data, rendered views and match results.

## Discover inputs

| Task | Command or operation | What to check |
|---|---|---|
| Create a map | `new-fixture --template default --terrain-size 192x160 --playable-size 128x96 --default-height 8 --starts 4 --out NEW_DIR/map.scenario` | Terrain sides: multiples of 16 from 128 to 1024. Explicit playable sides: multiples of 32 from 64 through the terrain side. Use `--with-starts` for two or `--starts N` within the installed player limit. |
| Find objects | `list-assets --query KIND:filter`, `inspect-objects --query TEXT` | Omit the asset query to list categories. Copy exact IDs. Object queries count direct children and return up to 100 details. Not every category supports creation. |
| Check components | `inspect-canvases`, `inspect-settings` | Read the actual grid, palette, locks, player slots, water indices and supported properties. Use the reported spelling and case for enums. |
| Check the result | `validate-map` | Native validation covers child nodes, components, root and players, followed by data errors. Check `valid`, `errors`, `total` and up to 200 `issues`. `ok` indicates command success only. |

## Edit the scene

| Task | Operations | Behavior |
|---|---|---|
| Sculpt | `sculptTerrain` | Round brush along a point or path. Set, add, smooth or create a two-point ramp. Checks edited vertices and unchanged neighbors after saving. |
| Change surfaces | `replaceLandTile`, `paintLandTile`, `paintLandTilePath`, `paintCanvas`, `setWaterTile` | Replace a whole material slot or paint individual regions. Water uses existing slots. Query `sample-canvas` or `inspect-land-tile`. Allow one level of color variation per channel. |
| Paint flow and masks | `paintWaterFlow`, `paintImpass`, `paintImpassPath` | [Overlapping strokes](../samples/plans/overlap-brushes.json) apply in plan order. Preview reports original values. Final checks include flow RGB and untouched edges, and separate masks per pass type. |
| Place and edit | `addObject`, `editObject`, `copyObject`, `deleteObject`, `placeEntity`, `editEntity` | Use direct layer children and unique names for objects. Entities use selectors. Starts have dedicated operations. Test visual, squad, splat, light, SCAR marker and waypoint path assets on a copy. |
| Scatter | `scatterObjects` | Seeded sampling enforces center spacing against existing direct 3D objects and earlier scatters. It does not predict other planned placements, collisions or routes. |
| Modify paths | `editSpline`, `deleteSpline` | Replace ordered control points, change road width or interpolation, or delete a named path. Composite roads are protected; other lines in a wall group are preserved. |
| Change properties | `setScenario`, `setPlayer`, `setTerrain`, `setLayer`, `setWaterTile`, `setAtmosphereState` | Existing maps change only where specified. Unlock a layer in its own edit. Change embedded light, wind and time settings, not external atmosphere presets. |
| Check appearance | `screenshot --overlay GridLines --guides playable,chunks --out NEW_DIR/map.png` | Capture an overview and a clean detail from a fixed camera. Some markers and labels depend on the view. Confirm object state separately. |

## Transfer canvases

`export-canvases --map MAP --out NEW_DIR` exports all seven PNGs. Use `--query land,water` to select a subset. `--out` names a directory, not a file.

| Canvas | Decoded format | Import |
|---|---|---|
| `land`, `water` | Gray16 | `importHeightMap` or `importWaterHeightMap` with explicit elevation mapping |
| `snow` | Gray16 | `importCanvas` |
| `colour`, `flow` | BGRA32 | `importCanvas` |
| `interactivity`, `foam` | Gray8 | `importCanvas` |

Keep the target grid dimensions and pixel format for `importCanvas`. Re-exported decoded pixel hashes must match. Do not treat a grayscale elevation value as a world height.

## Build the valley

Run in PowerShell 7 at the repository root after deploying the CLI. Each stage saves a new bundle. The script stops on failure and never reuses an output directory.

```powershell
$game = Read-Host 'Age of Empires IV installation directory'
$cli = Join-Path $game 'AoE4MapCLI.BridgeHost.exe'
$run = New-Item -ItemType Directory -Path "artifacts/valley-$(New-Guid)" -Force
$map = "$run/base/map.scenario"
& $cli new-fixture --with-starts --out $map
if ($LASTEXITCODE) { throw 'new-fixture' }
foreach ($stage in 'sculpt-valley','paint-canvases','scene-objects','edit-objects','editor-settings','dusk','woodland') {
    $plan = "samples/plans/$stage.json"
    $next = "$run/$stage/map.scenario"
    & $cli plan-validate --plan $plan
    if ($LASTEXITCODE) { throw "validate $stage" }
    & $cli apply --map $map --plan $plan --dry-run
    if ($LASTEXITCODE) { throw "preview $stage" }
    & $cli apply --map $map --plan $plan --out $next
    if ($LASTEXITCODE) { throw "save $stage" }
    $map = $next
}
$report = & $cli validate-map --map $map | ConvertFrom-Json
if ($LASTEXITCODE -or !$report.valid) { throw 'Inspect native validation errors' }
& $cli screenshot --map $map --out "$run/shot/valley.png" '--eye=13,42,-51' '--target=0,4,2'
if ($LASTEXITCODE) { throw 'screenshot' }
```

The [sculpt plan](../samples/plans/sculpt-valley.json) sets a ramp from 0 to 13 and a lake surface at 2. The [woodland plan](../samples/plans/woodland.json) replaces the grid material while preserving the sand path, then scatters 27 and 12 birches. Check the ramp midpoint near 6.5, shoreline, path, trees and dusk lighting. Catalogs and templates can vary between installations.

![Native viewport of the finished valley](valley.jpg)

See the [map recipes](../skills/aoe4-map-cli/SKILL.md) for complete operation examples and [camera recipes](../skills/aoe4-map-camera/SKILL.md) for matched views and motion.
