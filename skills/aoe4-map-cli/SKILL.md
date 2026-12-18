---
name: aoe4-map-cli
description: Create, edit, and validate Age of Empires IV scenario bundles with AoE4MapCLI. Use for terrain sculpting, canvas PNG transfers, materials, water, grass, props, squads, SCAR markers, paths, object scattering, players, layers, lighting, roads, walls, traversal masks, editor diagnostics, and map builds.
---

# AoE4MapCLI

Run `./AoE4MapCLI.BridgeHost.exe` from the Age of Empires IV installation on Windows. Bring the complete map folder, a JSON plan and its inputs (such as PNGs). Check `--version`, `--help` and `probe` first. On failure keep the exit code and stderr. A preview or a file on disk is not proof of a successful save.

~~~powershell
$cli = './AoE4MapCLI.BridgeHost.exe'
$work = (Resolve-Path (Read-Host 'Project directory containing maps, plans and previews')).Path
& $cli --help
& $cli probe
& $cli inspect --map "$work/maps/source/map.scenario"
~~~

## Working sequence

1. Create a test map with `new-fixture --with-starts --out NEW_DIR/map.scenario` or read an existing map with `inspect --map MAP`. `--terrain-size` accepts a square side or `WIDTHxHEIGHT`, multiples of 16 from 128 (default) to 1024. A 160x128 fixture had 161x129 vertices and a 128x96 playable area. At 768, the counts were 769 and 736 per side. A side of 1024 may fail during native save. Check the installed limits and actual `playableWidth`, `playableHeight` and `scenarioType`. `--scenario-type` accepts `Campaign`, `SingleplayerMod` or `Multiplayer`; omit to keep the template default. A new scenario is not a packaged skirmish map. Keep `trace=` and the last `stage=` on failure.
2. Keep every map in its own directory with all sidecars and layers. Use a new sibling directory under an existing parent for output. Preserve the `.scenario` filename. Open that file in the editor, not a renamed or detached copy.
3. Use UTF-8 JSON containing only `"schemaVersion": 1` and `"operations": [...]` (1-256 operations). Validate, preview, then save. Finish land and water before placing starts, entities, materials and masks that depend on them.
4. Open the result in a new process and query each change. Compare the original file list and SHA-256 hashes before and after. Use the verified output for the next stage. On failure keep the diagnostic path; never deliver a staging directory.

~~~powershell
& $cli new-fixture --with-starts --terrain-size 768 --out "$work/maps/base/map.scenario"
& $cli plan-validate --plan "$work/plans/terrain.json"
& $cli apply --map "$work/maps/base/map.scenario" --plan "$work/plans/terrain.json" --dry-run
& $cli apply --map "$work/maps/base/map.scenario" --plan "$work/plans/terrain.json" --out "$work/maps/terrain/map.scenario"
& $cli inspect --map "$work/maps/terrain/map.scenario"
~~~

### Discover settings and assets first

Example: `new-fixture --template default --terrain-size 192x160 --playable-size 128x96 --default-height 8 --starts 4 --out NEW_DIR/map.scenario`. Explicit playable sides are multiples of 32 from 64 through the terrain size. Base elevation is 0-200. Use `--starts 0..16` within the installed player limit or `--with-starts` for two, never both.

~~~powershell
$map = "$work/maps/base/map.scenario"
& $cli inspect-settings --map $map
& $cli inspect-canvases --map $map
& $cli list-assets --map $map
& $cli list-assets --map $map --query Visual:birch_med_wild.rgm
& $cli inspect-objects --map $map --query valley_props
~~~

`inspect-settings` returns properties, enums, players, water slots and atmosphere indices. `inspect-canvases` reports grids, locks, brushes and palettes. Run `list-assets` without a query for categories, then use `KIND:filter` for exact IDs. Both asset and object searches show at most 100 details. Narrow by name, layer or keyword. A listed asset is not necessarily creatable. Use supported `properties` with case-sensitive names and enums; colors use `#RRGGBB`.

## Edit recipes

Each block is a separate plan. Look up local blueprint and material IDs and adapt the coordinates and layers. Preserve field names and case.

### Land and water elevation

~~~json
{"schemaVersion":1,"operations":[
  {"op":"importHeightMap","image":"land.png","minHeight":0,"maxHeight":100},
  {"op":"importWaterHeightMap","image":"water.png","minHeight":0,"maxHeight":100}
]}
~~~

Resolve images relative to the plan. Use 8- or 16-bit grayscale PNG, not RGB or indexed color. Absolute height = min + gray fraction * (max - min), with 0 <= min < max <= 200. On centered unit grids, columns increase along +X and rows along -Z. Match `inspect.width` and `height`. When scaling up, redesign relief, basins, level bases, resource spacing and access routes.

For a local adjustment, use a separate plan without absolute range fields:

~~~json
{"schemaVersion":1,"operations":[
  {"op":"importHeightMap","image":"mask.png","mode":"additive","displacement":4}
]}
~~~

Match the vertex grid exactly. Black preserves height, white applies the full offset, and gray scales it. Use `subtractive` to lower terrain. Keep two black rows and columns on each edge, at most 20,000 nonzero vertices and all results in 0-200. Check inside, edge, outside, water and existing object elevations. Use `importWaterHeightMap` for relative water changes and confirm land is unchanged. Water elevation says nothing about flow or navigation.

### Sculpt ridges, ramps and water

~~~json
{"schemaVersion":1,"operations":[
  {"op":"sculptTerrain","canvas":"land","mode":"set","points":[{"x":-26,"z":18},{"x":0,"z":26},{"x":26,"z":18}],"radius":17,"feather":0.9,"value":13},
  {"op":"sculptTerrain","canvas":"land","mode":"add","points":[{"x":-20,"z":20}],"radius":10,"feather":1,"value":5},
  {"op":"sculptTerrain","canvas":"land","mode":"smooth","points":[{"x":-20,"z":20}],"radius":10,"feather":0.25},
  {"op":"sculptTerrain","canvas":"land","mode":"ramp","points":[{"x":0,"z":0},{"x":0,"z":26}],"radius":6,"feather":0.5,"value":0,"endHeight":13},
  {"op":"sculptTerrain","canvas":"water","mode":"set","points":[{"x":-24,"z":-18},{"x":-8,"z":-20}],"radius":10,"feather":0.4,"value":2}
]}
~~~

A round brush takes `radius` 0.5-128 world units and `feather` 0-1 (0 is hard). Use one point or a 2-64 point path. Strokes accumulate in order. `add` accepts negatives, `smooth` takes no height and `ramp` needs two endpoints. Leave the outer two rows and columns untouched. Limit each height canvas to 20,000 distinct vertices per plan. Keep imports separate and save the terrain before placing grounded objects or trees.

### Detail canvases and PNG round trips

~~~json
{"schemaVersion":1,"operations":[
  {"op":"paintCanvas","canvas":"grass","points":[{"x":13,"z":-12},{"x":26,"z":-7}],"size":11,"value":"data:art/scenarios/grass/types/flower_daisy.gdf","height":160,"state":"Normal"},
  {"op":"paintCanvas","canvas":"colour","points":[{"x":13,"z":-12},{"x":26,"z":-7}],"size":11,"value":"#74B866"},
  {"op":"paintCanvas","canvas":"snow","points":[{"x":-20,"z":22}],"size":9,"value":0.25},
  {"op":"paintCanvas","canvas":"interactivity","points":[{"x":0,"z":0}],"size":3,"value":3},
  {"op":"paintCanvas","canvas":"waterTile","points":[{"x":-18,"z":-19}],"size":5,"value":0}
]}
~~~

Square brush `size` is an odd number of cells from 1 to 31. Grids vary by canvas. Find grass with `list-assets --map MAP --query Grass:daisy`; use height 0-255 and `Normal`, `Crushed` or `Burnt`. Snow depth is 0-10, interactivity is an integer from 0 to 63, and water uses an existing slot. Check `sample-canvas --map MAP --query grass "--at=13,-12;26,-7"` and change `--query` for other canvases.

`export-canvases --map MAP --out NEW_DIR` writes seven native PNGs to a new directory. Select a subset with `--query colour,flow`. To import, keep the dimensions and decoded formats: BGRA32 for `colour,flow`, Gray16 for `snow`, Gray8 for `interactivity,foam`. Use plan-relative inputs up to 32 MiB each. Save verifies re-exported pixel hashes. Keep this plan separate from brushes and flow operations. Use height imports with explicit ranges for `land,water`.

~~~json
{"schemaVersion":1,"operations":[
  {"op":"importCanvas","canvas":"colour","image":"planes/colour.png"}
]}
~~~

### Starts, entities and layers

~~~json
{"schemaVersion":1,"operations":[
  {"op":"setPlayerTeam","playerId":1,"teamId":0},
  {"op":"setPlayerStart","playerId":1,"x":24,"z":-12},
  {"op":"addLayer","name":"Settlements"},
  {"op":"placeEntity","blueprint":"building_town_center_chi","layer":"settlements","owner":1,"x":24,"z":-12}
]}
~~~

Use `list-entities --map MAP --query town_center` to find exact IDs and `inspect-entities --map MAP --query settlements` for readback. Player slots are 1-16 (native IDs 1000-1015); neutral owner is 0. Move a unique existing marker with `setPlayerStart`. For a slot without a marker use `{"op":"createPlayerStart","playerId":1,"layer":"starts","x":24,"z":-12}` on an existing or previously created layer. `{"op":"deletePlayerStart","playerId":1}` removes only the marker. Use one start operation per player per plan, never `placeEntity` for starts. Add layers before placing content. Use 1-64 letters, digits, underscores or hyphens starting with a letter; prefer lowercase and avoid reserved Windows names. Batch independent `{"op":"renameLayer","from":"old","to":"new"}` or `{"op":"deleteLayer","name":"old"}` actions. Split chained renames, repeated names and edits referencing old, new or deleted names. Inspect `layerDetails` first. Default, locked, read-only and tagged layers have protections. Avoid deleting layers with starts or complex objects. Ordinary entities on deleted layers are lost; check `entitiesRemoved` in the preview.

Use `{"op":"addLayer","name":"winter_detail","layerSetTags":"winter patrol"}` for set tags or add `"locked":true` for a persistent lock. Do not place entities, starts or splines on a locked layer. Check `inspect.layerDetails` after saving. Tagged layers allow content edits but not renaming or deletion.

Use the exact target returned by the query. Select neutral resources with owner 0 and players by slot, not native ID:

~~~json
{"schemaVersion":1,"operations":[
  {"op":"editEntity","target":{"blueprint":"resource_gold_deposit_small","layer":"resources","owner":0,"x":12,"z":8},"x":21,"z":-16,"yawDegrees":90},
  {"op":"deleteEntity","target":{"blueprint":"resource_pickup_gold","layer":"resources","owner":0,"x":-11,"z":8.5}}
]}
~~~

Match a unique target within 0.01 per axis and edit it only once. Supply `x` and `z` together; Y defaults to sampled land height on a move. Supply `y` alone or with X/Z for absolute height. `yawDegrees` is an absolute rotation around world Y; it resets tilt and can be used without moving. `placeEntity` also accepts `y`, `yawDegrees` and `properties`, e.g. `{"Scale":1.3,"DisplayName":"artisan"}`. In `editEntity`, `target.owner` selects the old owner and top-level `owner` sets the new one. Verify ownership, position, orientation and properties with `inspect-entities`. `countsByBlueprint` includes all matches beyond the 100-detail limit, not resource quantities. Check bridge clearance and routing separately.

### Scene objects, squads, lights and markers

#### Playable military formations

For a skirmish map, controllable pre-placed troops must be `Squad` scene objects
created with `addObject` and an exact installed `sbps/...` asset. `placeEntity`
creates a single `Entity`; it may render, but can lack the normal selection panel
and be nearly uncontrollable in-game. Do not silently substitute another unit:
query `list-assets --map MAP --query Squad:unit_name`, convert only unique
same-unit matches, and leave unmatched units as-is with a report.

- Preserve the original layer, player slot, X/Y/Z and facing. Bridge matrix
  facing uses `yawDegrees = -atan2(m02,m00) * 180/pi`; verify the saved
  orientation by reopening the output.
- Use player slots 1-16 for ownership. Do not depend on lobby civilization
  selection to remap a placed unit, and do not add cross-civilization
  compatibility unless explicitly requested.
- After saving, check Squad counts and every converted unit's asset, owner,
  layer, position and orientation. Then build/install the SGA and perform an
  actual in-game select, move and attack check; editor readback alone is not
  gameplay proof.

~~~json
{"schemaVersion":1,"operations":[
  {"op":"addLayer","name":"valley_props"},
  {"op":"addObject","kind":"Visual","layer":"valley_props","name":"birch","asset":"data:art/environment/biome_temperate_deciduous/trees/birch_med_wild/birch_med_wild.rgm","x":15,"z":-12,"yawDegrees":30,"properties":{"Scale":1.4}},
  {"op":"addObject","kind":"Splat","layer":"valley_props","name":"track","asset":"data:art/scenarios/textures/splats/civilizations/dirt/road_2m_dirt_path_a.rrmaterial","x":11,"z":-8,"yawDegrees":40,"scale":[3,9]},
  {"op":"addObject","kind":"Squad","layer":"valley_props","name":"worker","asset":"sbps/races/abbasid/unit_villager_1_abb","owner":1,"x":12,"z":-10},
  {"op":"addObject","kind":"Light","layer":"valley_props","name":"warm_light","x":14,"z":-12,"y":4,"properties":{"LightType":"Point","Colour":"#FFCE80","Intensity":3,"AttenuationEnd":12}},
  {"op":"addObject","kind":"ScarMarker","layer":"valley_props","name":"valley_lookout","asset":"markers/Camera","x":0,"z":10},
  {"op":"addObject","kind":"WaypointPath","layer":"valley_props","name":"valley_route","points":[{"x":0,"z":0},{"x":0,"z":10},{"x":0,"z":22}]}
]}
~~~

`Visual` is decorative, not harvestable. `Squad` needs a squad ID and player slot. `Splat` uses 2D `scale` without y. `Decal` takes an asset and `FogVolume` does not; both accept 3D `scale`. Test those two on a small copy first. Paths and SCAR markers need globally unique identifiers of up to 64 letters, digits or underscores starting with a letter or underscore. They do not generate scripts.

Use `inspect-objects` to find direct children by layer and unique name. This example targets the previous result. Give each copy a new name. Multiple copies can share a source; edit or delete the source in another plan.

~~~json
{"schemaVersion":1,"operations":[
  {"op":"addLayer","name":"orchard"},
  {"op":"copyObject","layer":"valley_props","name":"birch","toLayer":"orchard","newName":"birch_east","x":20,"z":-10,"yawDegrees":100,"properties":{"Scale":1.2}},
  {"op":"editObject","layer":"valley_props","name":"worker","toLayer":"orchard","x":18,"z":-12,"owner":2},
  {"op":"editObject","layer":"valley_props","name":"valley_route","points":[{"x":12,"z":-10},{"x":0,"z":0},{"x":0,"z":24}]},
  {"op":"deleteObject","layer":"valley_props","name":"track"}
]}
~~~

### Replace materials and scatter trees

~~~json
{"schemaVersion":1,"operations":[
  {"op":"replaceLandTile","from":"_design_metrics/gb_grid_light","to":"biome_temperate_deciduous/dirt/dirt_grass_patch_a_lush"},
  {"op":"addLayer","name":"birch_grove"},
  {"op":"scatterObjects","layer":"birch_grove","name":"grove","asset":"data:art/environment/biome_temperate_deciduous/trees/birch_med_wild/birch_med_wild.rgm","x":25,"z":0,"radius":17,"spacing":3.5,"count":27,"seed":904,"minScale":0.8,"maxScale":1.5}
]}
~~~

`replaceLandTile` changes a material slot across the map. `from` must occur once, `to` must be installed and not already in the palette. Use once per plan without material brushes. `scatterObjects` places `Visual` objects in a circle using a nonnegative seed, 1-512 per stroke and up to 1024 per plan. It avoids wet points. `spacing` checks centers of existing 3D objects and earlier scatter results, not model collisions. Use `inspect-objects --map MAP --query birch_grove` to find individual objects such as `grove_1`. Use resource entities for harvestable trees.

### Scenario, player, terrain, water and dusk settings

~~~json
{"schemaVersion":1,"operations":[
  {"op":"setScenario","properties":{"Name":"Birch Valley","StartLocation":"Fixed","CameraOverrideGlobalSettings":true,"CameraHeight":32}},
  {"op":"setPlayer","playerId":2,"properties":{"Status":"AI","AIDifficulty":"Hard","LockAIDifficulty":true}},
  {"op":"setLayer","layer":"valley_props","properties":{"Description":"Birch grove","LayerSetTags":"spring"}},
  {"op":"setTerrain","properties":{"CompositeMinHeightEnabled":true,"CompositeMinHeight":0.5}},
  {"op":"setWaterTile","index":0,"properties":{"DeepWaterColour":"#235C8A","DeepWaterDepth":1.5,"IsReflective":true}},
  {"op":"setAtmosphereState","index":0,"properties":{"TimeOfDayProp":"Dusk","SunLightOrbit":235,"SunLightAngle":16,"SunLightDiffuseColour":"#FFAD69","SunLightDiffuseIntensity":12,"AmbientScale":4,"WindStrength":12,"WindDirection":180}}
]}
~~~

Inspect settings first. This example needs `valley_props`, water slot 0 and embedded atmosphere state 0. External presets are not rewritten. Group properties by target. Changing `ScenarioType` does not reset players. Unlock a layer with `{"op":"setLayer","layer":"valley_props","properties":{"IsNodeLocked":false}}` and save before editing its contents. Compare lighting and water color from the same camera.

### Continuous walls

Use `addWallSpline` for one native slotted spline (`SlottedSplineGroupBlueprint` / `SlottedSplineBlueprint`). The engine fills the span and handles endpoints and bends. Give two endpoints for straight walls and add points only at turns. The map bounds and endpoint distance determine length. A row of `placeEntity` objects or a road spline will not form a continuous wall.

~~~json
{"schemaVersion":1,"operations":[
  {"op":"addLayer","name":"city_walls"},
  {"op":"addWallSpline","name":"North Wall","layer":"city_walls","blueprint":"building_defense_wall_chi","owner":1,"points":[{"x":-37,"z":-18},{"x":15,"z":-18},{"x":33,"z":0},{"x":33,"z":24}]}
]}
~~~

1. Find a full wall blueprint with `list-entities --map MAP --query building_defense_wall_chi`. This example uses a tested Chinese stone wall. Avoid `_gate`, `_bastion` and `_tower` variants. Use a player slot (1-16) or 0 for neutral. Omit `addLayer` for an existing writable layer.
2. Provide 2-64 world X/Z `points` at least 0.5 units apart. Leave room for corner and end models. The CLI checks bounds. The engine determines grounding, width, segments and corners; omit `width`. Test slopes, tight bends and shores separately.
3. Preview with `apply --map MAP --plan PLAN --dry-run`, then save with `apply --map MAP --plan PLAN --out OUTPUT_MAP`. Check blueprint, owner and points with `inspect-wall-splines --map OUTPUT_MAP --query city_walls`. Inspect joints and endpoints in a screenshot. This does not create gates or verify in-game blocking, wall access or gate operation.

### Resources and objectives

Plan for the requested mode, player count, teams, terrain, opening pace and abundance. Starts and town centers alone are not a complete economy. Story maps can intentionally favor one side. Preserve unrelated placements on partial edits.

| Category | Placement checks |
|---|---|
| Trees | Use accessible starting groves and later reserves. Keep exits, expansion space and gathering loops clear. |
| Gold and stone | Separate early and distant deposits. Leave space for camps, gathering and paths. Compare detours, exposure and terrain bottlenecks across starts. |
| Sheep and food | Place starting flocks and scouting finds according to the mode. Add berries, deer or fish where appropriate. Compare actual routes, not straight-line distances. |
| Relics and sacred sites | Distinguish pickups from capture objectives. Choose contestable dry ground with access for both sides. Follow the requested counts, ownership and rules. |

- Sketch opening, expansion and contested regions. Compare quantities, access and exposure across allied and opposing starts without requiring mirror symmetry. Reserve space for buildings, gates, fords and routes.
- Query `list-entities --map MAP --query KEYWORD` with `tree`, `gold`, `stone`, `sheep`, `relic` or `sacred`. Use exact local IDs with `placeEntity` on dedicated layers. Use `owner: 0` only for neutral objects. Do not infer stock or interactions from catalog entries.
- Reopen and check blueprint counts, ownership, positions, dry working space and access. Use terrain and mask queries for screening. Report placement, gathering, sheep conversion, relic pickups, captures and victory conditions separately as untested unless observed in the requested mode.

Paint flow after saving terrain and water: `{"op":"paintWaterFlow","x":0,"z":24,"size":3,"strength":0.75,"directionDegrees":90}`. Use odd sizes 1-31, strength 0-1 and angle [0,360). Strokes may overlap; leave a one-cell margin. Compare interior, edge and distant RGB values with `inspect-water-flow --map MAP "--at=0,24;1,25;0,-24"`. This does not test animation.

For native 3D stills and video, load **aoe4-map-camera** from `skills/aoe4-map-camera/SKILL.md`.

Run `export-minimap --map MAP --out NEW_DIRECTORY/NAME.tga` on a complete dedicated bundle. Keep the native true-color TGA and SHA-256. It is not a MegaTile, a menu test or a publishable mod.

For a local Crafted Map, copy a complete Multiplayer bundle into `assets/scenarios/MAP/` in a copy of an official wizard project. For a native map card, first run `export-minimap --map MAP.scenario --out NEW_DIRECTORY/MAP_mm_generated.tga` and put the TGA beside the matching scenario in the build copy. Close the editor. From the game directory run `EssenceEditor.exe --build_mod PROJECT.aoe4mod --build_path NEW_OUTPUT --intermediate_path NEW_CACHE --no_burn_window --burn_log_path BUILD_LOG`. Use double hyphens. Check the exit code, burn log and `extension/MOD/MOD.sga` hash. For local testing use a separate `mods/extension/local/MOD/` folder without overwriting other mods. Record the Crafted Maps selection in single-player skirmish and actual match start. A local archive is not a public upload.

### Native road strips

Get the exact material ID with `list-strip-materials --map MAP --query road`. Use a writable layer or add it first:

~~~json
{"schemaVersion":1,"operations":[
  {"op":"addRoadSpline","name":"East track","layer":"roads","material":"civilizations/dirt/road_4m_dirt_cart_a","width":4,"points":[{"x":0,"z":12},{"x":25,"z":18}]}
]}
~~~

Use width 0.5-32 and 2-64 ordered world points. Reopen with `inspect-road-splines` to verify order, layer, width and material resolution. A strip is not a paving brush and does not change the passability mask. Test appearance and movement separately.

Inspect road or wall splines first. Select by `layer`, `name` and `kind`. `points` replaces the entire path. Roads require a single strip; `mode` accepts `Linear`, `CatRom` or `BSpline`. For `deleteSpline` keep only `op`, `kind`, `layer` and `name`.

~~~json
{"schemaVersion":1,"operations":[
  {"op":"editSpline","kind":"road","layer":"roads","name":"East track","mode":"CatRom","properties":{"Width":6,"RemoveGrass":true},"points":[{"x":0,"z":12},{"x":12,"z":9},{"x":25,"z":18}]},
  {"op":"editSpline","kind":"wall","layer":"city_walls","name":"North Wall","points":[{"x":-36,"z":-26},{"x":28,"z":-26},{"x":36,"z":6}]}
]}
~~~

### Ground materials and passability masks

~~~json
{"schemaVersion":1,"operations":[
  {"op":"paintLandTilePath","material":"biome_temperate_deciduous/sand/sand_pebble_beach_a","width":3,"points":[{"x":-12,"z":0},{"x":12,"z":0}]},
  {"op":"paintImpassPath","passType":"infantry","blocked":true,"points":[{"x":-12,"z":0},{"x":12,"z":0}]}
]}
~~~

- Find local IDs with `list-land-tiles --map MAP --query sand`. Read the dominant material with `inspect-land-tile --map MAP --at=18,0`. `paintLandTilePath` paints a visual surface 1-63 units wide, not a native road. Square brush: `{"op":"paintLandTile","material":"ID","x":18,"z":0,"size":3}`.
- Query `list-pass-types --map MAP`. `paintImpassPath` edits manual blocking. `blocked:false` removes manual blocking, not terrain restrictions. Square brush: `{"op":"paintImpass","passType":"infantry","x":18,"z":0,"size":3,"blocked":true}`. Inspect with `inspect-impass` or `inspect-impass-path`. Masks are not routes.
- Both square brushes take odd `size` values 1-31 and can mix with their respective path brushes. The last stroke wins on the same canvas and pass type. Preview values refer to the original map; reopen for final values.

## Check scale and results

Run `validate-map --map MAP`. `ok` means the command ran; `valid` means native validation reported no errors. Check `errors`, `total` and up to 200 `issues`. Use `screenshot --map MAP --overlay GridLines --guides playable,chunks --out NEW_DIR/grid.png` for bounds, then take clean close-ups. Keep native screenshots, query output and source hashes. Do not infer script or gameplay behavior from screenshots.

~~~powershell
& $cli inspect-terrain-area --map "$work/maps/final/map.scenario" '--at=90,96;186,192' --step 1
& $cli sample-heights --map "$work/maps/final/map.scenario" '--at=-231,-155;-211,-66;138,144'
& $cli sample-water-heights --map "$work/maps/final/map.scenario" '--at=-231,-155;-211,-66;138,144'
& $cli inspect-impass-path --map "$work/maps/final/map.scenario" --query infantry '--at=-12,0;12,0'
~~~

- Routes: `inspect-route-connectivity --map MAP --query infantry "--at=-18,0;18,0;-19,-2;19,2"` takes start, end and rectangle corners (min, max), up to 20,000 cells. Check `connected`, `reason` and turns for each installed vehicle, boat or other pass type. This is four-neighbor mask connectivity, not game navigation.
- Buildings: `inspect-building-footprints --map MAP --query buildings` matches layers or blueprints. Review `unmeasured`, `overlapPairs`, `touchingPairs` and `minimumClearance`. Only matched direct `building_*` entities participate. Axis-aligned X/Z editor bounds can overestimate rotated footprints and do not test placement in game.
- Bases: specify `xMin,zMin;xMax,zMax`. Sample the whole area at step 1 or finer. Record count, height range, largest adjacent slope, wet count and maximum depth. Split areas above 20,000 points. `wetSamples: 0` is a sample result, not a collision, occupancy or connectivity check.
- Mountains and rivers: both height commands accept up to 64 ordered pairs or default to 25 points. Compare revisions at identical coordinates. Positive water minus land means submerged. Sample river beds, shallows, coasts and bases separately.
- Report save/readback and source hashes, editor display, and actual building, movement, gathering, boating and match tests separately. Only claim what was observed.
