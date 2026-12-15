# Runtime verification

These are reference observations from individual fixtures, not a claim that every release ran every test. Use the [smoke test guide](../tests/smoke/README.md) to repeat them. Keep CLI readback, rendered output and gameplay observations separate.

## Package and startup

The [offline test](../tests/release.ps1) extracts the package without game files. It checks the file list, hashes, version, help, sample plans, Skill recipes and expected errors. The EXE uses .NET Framework, not the `dotnet` launcher.

For native checks, install the CLI beside the editor and run `probe`. The host loads the installed assemblies at runtime, creates the application context, composes the editor services with a CLI configuration, initializes the Bridge and loads its data. A successful probe returns `stage: bridge-loaded`. It does not open a map or start a match.

The [round-trip test](../tests/smoke/smoke.ps1) creates a map, inspects it, saves a complete copy and reopens the published path in a separate process. It compares dimensions, scenario type, cell size, layers and player slots, then checks hashes of the original files. The default 128-unit fixture had 129x129 height vertices and cell size 1.

## Creation and editing

| Test | Reference checks |
|---|---|
| [Rectangles](../tests/smoke/rectangular-smoke.ps1) and [wizard](../tests/smoke/wizard-smoke.ps1) | Terrain 160x128 produced 161x129 vertices and a 128x96 playable area. A 192x160 fixture with explicit 128x96 playable area preserved four starts and elevation 8 at three points. |
| [Scenario types](../tests/smoke/scenario-type-smoke.ps1) | Campaign, SingleplayerMod and Multiplayer survived reopening. Type, player settings and victory conditions are separate checks. |
| [Save diagnostic](../tests/smoke/native-save-diagnostic.ps1) | A 1024x1024 request reached native save and exited without publishing a map. Passing dimension checks does not guarantee save success. |
| [Teams](../tests/smoke/team-smoke.ps1), [starts](../tests/smoke/starts-smoke.ps1) and [marker lifecycle](../tests/smoke/start-lifecycle-smoke.ps1) | Slots 1 and 2 mapped to native owners 1000 and 1001. Teams and moved coordinates persisted. Removing and recreating a marker gave counts 2, 1, 2 without changing the other marker or removing the slot. |
| [Layers](../tests/smoke/layer-ops-smoke.ps1), [batches](../tests/smoke/layer-batch-smoke.ps1), [start protection](../tests/smoke/layer-start-protection-smoke.ps1) and [metadata](../tests/smoke/layer-metadata-smoke.ps1) | Layer files and sidecars followed renames and deletes. Batches retained unrelated entities and starts. Conflicting references, protected deletes and writes to locked layers were rejected. Locks and set tags persisted. |
| [Entities](../tests/smoke/entities-smoke.ps1), [editing](../tests/smoke/entity-edit-smoke.ps1) and [properties](../tests/smoke/entity-properties-smoke.ps1) | A neutral deposit moved from (24.5,-14) to (21,-16), rotated 90 degrees and later changed elevation to 22.25 without changing horizontal position. The grouped count included 105 nodes despite a 100-detail limit. |
| [Buildings](../tests/smoke/buildings-smoke.ps1) and [footprints](../tests/smoke/building-footprints-smoke.ps1) | A 12x12 town center and 4x4 house first touched. Moving the house produced overlap, then a clearance of 3. Rotating a wall changed its projected box from 6x4 to about 4x6. These are axis-aligned editor bounds. |

## Terrain and water

- [Absolute height](../tests/smoke/heightmap-smoke.ps1): a 129x129 Gray8 gradient mapped to 10-70 produced 25 samples spanning about 17.53-62.47. The [Gray16 test](../tests/smoke/heightmap16-smoke.ps1) distinguished plateaus at 45.77707 and 45.92966.
- [Relative land](../tests/smoke/relative-height-smoke.ps1) and [relative water](../tests/smoke/relative-water-height-smoke.ps1): a half-gray mask and white mask raised samples by about 2.00784 and 4.0. Subtraction restored the baseline. Edge, outside and opposite-canvas controls remained unchanged. The [16-bit water test](../tests/smoke/relative-water-height16-smoke.ps1) also checked an offset of 1.83334.
- [Terrain area](../tests/smoke/terrain-area-smoke.ps1): check dry and wet rectangles, non-divisible steps, ordered samples and invalid ranges. A 96x96 region at step 1 includes 97x97 samples.
- [River](../tests/smoke/river-smoke.ps1): water minus land was about 6.04 in deep water, 0.55 in shallows and -13.96 on the bank. The [elliptical lake](../tests/smoke/lake-smoke.ps1) measured about 6.90 in the center and -2.12 near the edge.
- [Flow](../tests/smoke/water-flow-smoke.ps1): a 3x3 brush at strength 0.75 gave RGB (223,127,0) at 90 degrees and (32,128,0) at 270 degrees. The test compared nine painted cells and 16 surrounding controls. [Overlapping brushes](../tests/smoke/overlap-brushes-smoke.ps1) check the final order of writes.
- [Bank material](../tests/smoke/land-tiles-smoke.ps1), [paving](../tests/smoke/road-surface-smoke.ps1) and [ford sequence](../tests/smoke/ford-e2e-smoke.ps1): check the material at the bank, the path center and an unchanged outside point. Block and clear the ford, then reopen the final bundle. Paving does not create a road spline.

## Scene and viewport

The [valley workflow](scenario-editor-parity.md#build-the-valley) covers sculpting, canvas painting, object creation and editing, scene settings, lighting and deterministic scattering. [Canvas transfer](../tests/smoke/canvas-transfer-smoke.ps1) checks native diagnostics, seven PNG exports, five imports and re-exported pixel hashes.

[Road strips](../tests/smoke/road-spline-smoke.ps1) retained four ordered points, width 4 and an independently resolved material. [Wall splines](../tests/smoke/wall-spline-smoke.ps1) produced continuous straight and bent walls with endpoints, not rows of individual entities. [Path edits](../tests/smoke/path-edits-smoke.ps1) check changes and removal.

[Screenshot checks](../tests/smoke/screenshot-smoke.ps1) compare a 1280x720 overview, explicit camera and guided view. Verify PNG dimensions, opacity, color variation, different view hashes and unchanged source files. The renderer uses the installed Bridge without opening the editor's main window.

[Camera validation](../tests/smoke/camera-path-smoke.ps1) checks timing and rejects invalid expressions, singularities and unreachable motion. [Recording](../tests/smoke/record-smoke.ps1) inspects silent H.264 output with ffprobe. The separate [film test](../tests/smoke/battle-film-smoke.ps1) checks draft and final reel timing, cut offsets, Unicode paths, subtitles and audio on synthetic footage.

## Passability and gameplay

The [square brush](../tests/smoke/impass-smoke.ps1) changed nine infantry cells and preserved outside controls. The [path test](../tests/smoke/ford-route-smoke.ps1) blocked and cleared 37 sampled cells. In the [connectivity test](../tests/smoke/route-connectivity-smoke.ps1), a barrier blocked a narrow infantry search, a wider search found a 20-cell detour, and vehicles retained a 10-cell route.

Try `inspect-route-connectivity --map MAP --query TYPE --at=COORDINATES` on the river fixture. Quote the `--at` argument in PowerShell.

| Type | Start; end; minimum; maximum | Mask result |
|---|---|---|
| `infantry` or `vehicle` | `-18,0;18,0;-19,-2;19,2` | 36 cells across the shallows |
| `infantry` | `-18,24;18,24;-19,22;19,26` | 36 cells even across deep water |
| `water_default` | `0,-32;0,32;-8,-33;8,33` | 64 cells along the river |

The deep-water control shows why mask connectivity cannot certify unit movement.

## Mod packaging and match observations

The [minimap test](../tests/smoke/minimap-render-smoke.ps1) produced a 768x768 true-color TGA. The [Crafted Map build](../tests/smoke/crafted-build-smoke.ps1) uses an official wizard project and a Multiplayer bundle. With `-RenderMinimap`, it adds `MAP_mm_generated.tga` beside the scenario and checks the burned texture and SGA entry. This does not generate a MegaTile or publish a mod.

Earlier manual match checks observed the thumbnail in skirmish selection and the lobby, a successful start, a completed house and food collection. In a [same-team river control](../tests/smoke/river-game-controls-smoke.ps1), three villagers crossed the shallow ford, a road strip appeared separately from the paving, and a placed deposit showed 4,000 gold before mining. A bridge placed at bed elevation did not show a continuous deck. The [raised bridge plan](../samples/plans/river-raise-bridge.json) is a test candidate, not proof of crossing.

The [gentle-shore lake](evidence/lake-navigation/README.md) supported a dock and a fishing boat route. These observations apply to the tested scenarios only. They are not part of automated release CI.
