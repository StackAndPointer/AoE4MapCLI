# Map editing coverage

Choose the evidence that matches your question:

- **Offline:** the CLI accepted a plan or camera path. No game files were loaded.
- **Readback:** the installed Bridge saved a copy, reopened it and returned the expected values.
- **Viewport:** the CLI rendered the scene. This checks appearance, not gameplay.
- **Match:** a specific test map was played. Results apply to that setup only.

The release workflow tests the first level. The other levels require a separate installation. See [runtime checks](runtime-verification.md) and [acceptance criteria](coverage-verification.md) for ways to reproduce them.

## Verified workflows

| Area | Evidence | Limits |
|---|---|---|
| New scenarios | **Readback:** square and rectangular terrain, explicit playable area, base height, starts, Campaign, SingleplayerMod and Multiplayer. | A side of 1024 may pass input checks but fail during native save. A scenario type alone does not make a playable mod. |
| Terrain and water | **Readback:** 8/16-bit absolute imports, relative raises and cuts, round brushes, smoothing, ramps, lakes, river beds and shallows. **Viewport:** [wooded valley](scenario-editor-parity.md#build-the-valley). | Relative changes and sculpting have vertex limits. Positive depth does not establish navigability. |
| Surfaces and detail | **Readback:** land material replacement, point and path painting, grass, snow, color, interactivity, water slots and overlapping strokes. Seven PNG exports and five direct imports. | Grids and palettes vary. Land and water elevation imports need explicit mapping. Flow colors do not verify animation. |
| Players, starts and layers | **Readback:** teams, marker creation, movement and removal, layer batches, locks and tags. | Protected layers and conflicting operations are rejected. External references and arbitrary script dependencies are not resolved. |
| Objects and resources | **Readback:** entity transforms, ownership, properties, deletion, grouped counts, decorations, squads, lights, splats, SCAR markers, waypoints and seeded scattering. | Visual trees are not harvestable. Counts are not stock values. Decal and fog-volume transforms lack representative asset tests. |
| Roads and walls | **Readback:** add, edit and delete native road strips and slotted walls. **Viewport:** straight and bent walls. **Match:** a road strip appeared separately from painted paving. | Paving is visual. Wall splines do not create gates or establish in-game blocking. Composite roads have edit restrictions. |
| Movement and construction | **Readback:** manual pass masks, bounded connectivity, terrain statistics and building bounds. **Match:** villagers crossed a shallow ford, built a house and mined a placed deposit. | Masks can report a path across deep water. Bounds are not exact collision geometry. Bridge, vehicle and other unit routes need separate tests. |
| Lakes and docks | **Match:** a completed dock and [fishing boat route](evidence/lake-navigation/README.md) on a gentle lake shore. | Other hulls, minimum depth, river crossings and flow effects were not established. |
| Settings and lighting | **Readback:** scenario, player, terrain, layer, water and embedded atmosphere settings. **Viewport:** dusk lighting. | Existing settings change only where specified. External atmosphere presets are not rewritten. |
| Diagnostics and capture | **Readback:** native validation, catalog queries and sampling. **Viewport:** PNG overviews, explicit views, guides, overlays, silent MP4 and minimap TGA. | A valid scene can still have gameplay problems. Rendering requires a graphics session. |
| Map delivery | **Match:** a Multiplayer map built in a Crafted Map project appeared in the skirmish menu with a thumbnail and loaded into play. | The editor builds the SGA separately. No public mod upload, MegaTile pipeline or general guarantee for other modes. |

## Remaining editor gaps

The CLI does not offer arbitrary nested prefab editing, component reordering, script variable or startup command editing, audio-region painting, full metadata painting, batch baking, resizing existing maps or the GUI selection, clipboard and undo stack. Default fixtures may lack territory and camera-mesh components. Discovery does not imply a write command exists.

For commands and input constraints, see the [editor workflow guide](scenario-editor-parity.md). For a complete list of plan fields, see the [schema](map-plan.schema.json).
