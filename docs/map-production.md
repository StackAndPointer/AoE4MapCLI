# From terrain reference to scenario

## Choose the scale

Distinguish the editable scenario, the game mode and the packaged mod. Renaming a Campaign file does not turn it into a skirmish map. Read the scenario type, vertex dimensions, cell size and playable area with `inspect`.

- A square terrain side of 768 gives 769 vertices and a default playable side of 736. Leave room for the margin. Check native save before committing to a very large design.
- Reserve areas for buildings, walls, resources and exits, not just single start coordinates. A 96x96 test region is useful for a large map, not a universal building requirement.
- Measure ridge, valley and base elevations at fixed points. Increasing horizontal scale without increasing relief can flatten mountains. Adjust ridges selectively while protecting bases and waterlines.
- Design the bed and water surface separately. Positive water minus land means submerged, not navigable. Sample deep channels, shallows, fords and shorelines independently.

## Coordinates and stages

1. Use one dedicated directory per complete map. Keep the `.scenario`, `.info`, `.exclude`, `.override`, layer files and subdirectories together. Preserve the scenario filename across copies.
2. For a centered unit grid with terrain dimensions W by H, use a `(W+1)` by `(H+1)` image. Pixel column and row map to `x = column - W/2` and `z = H/2 - row`. Use 8- or 16-bit grayscale PNGs. Map absolute elevation as `min + grayFraction * (max - min)` with `0 <= min < max <= 200`. Convert each image to world heights before subtracting.
3. Save terrain and water before adding starts, buildings, props, surfaces and masks. After changing existing terrain, recheck object elevations. Find blueprint IDs and materials through the installed catalog.
4. For each stage run `plan-validate`, `apply --dry-run`, then `apply --out` into a fresh sibling directory. Open the result in a separate CLI process. Check the source file list and SHA-256 hashes before and after. A staging directory is not a finished result.

## Inspect a large map

Run from the game installation. The sample rectangle spans 96x96 units and includes both edges, so step 1 produces 9,409 samples. Adapt coordinates to your map.

```powershell
$cli = './AoE4MapCLI.BridgeHost.exe'
$map = (Resolve-Path (Read-Host 'Scenario file')).Path
& $cli inspect --map $map
& $cli inspect-terrain-area --map $map '--at=90,96;186,192' --step 1
& $cli sample-heights --map $map '--at=-231,-155;-211,-66;138,144'
& $cli sample-water-heights --map $map '--at=-231,-155;-211,-66;138,144'
& $cli inspect-impass-path --map $map --query infantry '--at=132,35;132,20'
& $cli inspect-building-footprints --map $map --query buildings
```

Review relief, slope, wet samples, depth, footprint overlap and minimum clearance. Split large regions below the 20,000-point limit. Zero wet samples do not guarantee placement or access.

## Deliverables

Keep source code, runtime package, scenario bundle and optional mod archive separate. Include reproducible input plans and images, not just a preview. For a Crafted Map, use a dedicated wizard project, a complete Multiplayer scenario and the [build checks](../tests/smoke/README.md#optional-checks). Record CLI readback, viewport appearance and gameplay separately using the [acceptance guide](coverage-verification.md).
