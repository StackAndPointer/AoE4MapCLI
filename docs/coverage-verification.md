# Acceptance criteria

Use these checks to decide whether a claim belongs in the [coverage table](map-editing-coverage.md). A catalog entry, field name or successful preview is not evidence of persistence.

## For every edit

1. Record the plan, input dimensions, scenario type and relevant asset IDs. Capture the input file list and SHA-256 hashes.
2. Run `plan-validate`, then `apply --dry-run`. Check targets and original values. A preview should not create an output bundle.
3. Apply to a fresh directory. Reopen in a new CLI process. Compare changed points, nearby controls, untouched layers and the source hashes.
4. Run `validate-map` and inspect errors. For visible changes capture matched views with and without guides. Record gameplay separately. On failure keep the stage, exit code and relevant diagnostics; redact machine-specific details before sharing.

## By feature

| Feature | Minimum evidence |
|---|---|
| Creation | Check both axes, playable area, scenario type and starts. Record template, requested size, installed limits and last native stage on failure. |
| Terrain | Test relative changes against non-flat terrain. Sample inside, at the boundary and outside. Check the other height canvas. Reverse a change and compare against baseline. |
| Objects and layers | Use unique targets and verify neighbors. Test protected layers, conflicting dependencies and valid batches. Distinguish object counts from resource stock. |
| Roads, rivers and lakes | Test road objects separately from surface brushes. For routes record start, target, unit class, arrival and detours. Observe flow animation separately from flow pixels. |
| Buildings and bases | Compare measured bounds against actual placement, overlap, slope, gathering space and exits. Mask and terrain queries are preflight checks. |
| Distribution | Distinguish minimap from MegaTile. Verify the official build output, archive, import, menu selection and match start separately. Keep the scenario and package manifests. |

## Gentle-shore lake procedure

1. Run the [lake build](../tests/smoke/lake-game-build-smoke.ps1) with `-GentleShore -Project PROJECT.aoe4mod`. Record the SGA hash and check it after installation in a dedicated test slot. Never overwrite an unrelated mod.
2. Select `lake_gentle_shore` under Crafted Maps in single-player skirmish. Add a medium AI on the same team to avoid interference. Choose high starting resources. Check the HUD for sufficient wood and confirm the starting town center is clear of the lake.
3. Compare dock previews on dry land, shore and open water. Count a success only after placement and construction finish. Record rejected attempts as well.
4. Produce a fishing boat. Send the same boat to the center, toward an unobstructed dry point, then back to the center. Record its actual stopping points. Compare with the [observed sequence](evidence/lake-navigation/README.md).
