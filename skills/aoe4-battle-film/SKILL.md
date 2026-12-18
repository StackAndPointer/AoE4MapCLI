---
name: aoe4-battle-film
description: Produce, reshoot or recut historical short films using Age of Empires IV and MapCLI. Use for new or existing scenario staging, terrain-aware scene density, storyboards, native camera capture, Microsoft cloud Mandarin narration, music, subtitles, mixing and delivery checks.
---

# Age of Empires IV historical films

Start with the geography and changes the audience must understand. **MapCLI captures a silent native editor viewport without game AI, SCAR or battle simulation.** Use staged map versions, camera movement, edits and sound to convey events. Credit the result as a map reenactment. Actual gameplay requires separate footage.

## 1. Plan the project

- Look for reusable maps, shot lists, cached narration, rushes and edit lists. For recuts or review, resume at the relevant step. Keep media and outputs in a dedicated project `edit/` folder outside the game, source maps and Skills.
- From the game directory in PowerShell 7 check `./AoE4MapCLI.BridgeHost.exe --help` and `probe`. Check the graphics session, Python 3.11+, FFmpeg and ffprobe on PATH, `libx264`, the `ass` filter and appropriate fonts. The three bundled scripts use the Python standard library. Check any cloud speech client and optional editing tools separately.
- Verify dates, locations, chronology and disputed details. Record sources and open questions in `project.md`. Separate historical evidence, terrain inference and dramatization. Avoid unsupported claims about causes of death, troop numbers or gates.
- Open on a visible action or landmark. Establish location, cause, obstacle, turning point and outcome, then return to the opening landmark. For each shot note ID, scene version, subject, framing, motion, voice, sound and expected frames before recording in bulk.

## 2. Choose and stage the map

Follow `aoe4-map-cli` (`../aoe4-map-cli/SKILL.md` in source, `../../SKILL.md` in the ZIP) and [aoe4-map-camera](../aoe4-map-camera/SKILL.md). See [production examples](references/productions.md) for two workflows.

- **Existing map:** record relative paths and SHA-256 for the complete bundle. Inspect it and scout with screenshots. Save copies with the same scenario filename. Derive day, night and departure versions from a verified base to avoid stray figures and camps in empty shots.
- **New location or requested new map:** start from `new-fixture --scenario-type Campaign`. Block out terrain, water and settlements before materials, routes, walls, gates, buildings, trees and people. Keep the deliverable separate from marker-free filming copies. Do not rename an old map to represent a new location.
- For each plan run `plan-validate`, `apply --dry-run` and `apply --out` into a fresh sibling folder. Check exit codes, JSON `ok` and independent readback. Check footprints, wall endpoints, gate entities, road centerlines and `inspect-impass`. Editor masks are not in-game routes. Recheck source hashes.
- Fit density to visible road width and figure spacing. Narrow columns, break up long groups and leave room at turns. Keep foreground silhouettes clear. Suggest scale with depth and surroundings. Review overhead and actual camera views.
- For skirmish gameplay maps, place controllable formations as `Squad` objects with exact same-unit `sbps/...` assets, not single `Entity` placements. Keep owner, layer, position and facing; report units with no exact SBP match instead of substituting. Do not attempt cross-civilization remapping. See [aoe4-map-cli](../aoe4-map-cli/SKILL.md#scene-objects-squads-lights-and-markers).
- After packaging and installing, verify each map loads in the game's local Crafted Maps list, then test selecting and commanding a pre-placed formation in an actual match. A successful build or editor readback does not establish in-game control.

## 3. Time narration before capture

For Mandarin use Microsoft cloud voice `zh-CN-YunxiNeural` by default. Separate caption text from pronunciation text. Cache each line with audio, word boundaries and settings. When unavailable, retain the script and flag missing audio instead of silently substituting a local model. See [post-production](references/post.md).

Round lead-in plus measured last-word end plus tail up to a whole frame. Narration may span shots. Time titles, silent views and credits independently. Each [sample reel](references/reel.json) covers one staged map. Measure coordinates on the actual map.

- `fps` is the final frame rate. `handles` adds still frames at each end of each shot. Give each shot a unique `id`, net `frames`, `from` and optional `to`. Each pose has `eye` and `target` with Y up. Omit `to` for a hold. `move` is `linear` (default), `ease-in-out` or `smooth`. Shots use hard cuts.
- [reel.py](scripts/reel.py) writes `camera.json` and `timeline.json` into a new folder. Use zero-based frames and half-open intervals. `cut` is the planned reel cut, `sourceIn` skips the head handle, `editIn` is the net reel timeline position and `frames` is net duration. `sourceFrames` includes handles; `editFrames` excludes them. Split reels above 128 keyframes, 600 seconds or 21,600 frames.

Run from the game installation. Point `$film` at this Skill, `$edit` at an existing separate project and `$map` at the filming copy. Adapt the example as `day.json`. Give each retake a fresh name.

~~~powershell
$film = (Resolve-Path './skills/aoe4-battle-film').Path
$edit = (Resolve-Path (Read-Host 'Existing project edit directory')).Path
$map = "$edit/maps/day/map.scenario"
$cli = './AoE4MapCLI.BridgeHost.exe'
function Shoot-Reel([string]$take, [switch]$Preview) {
    $dir = "$edit/$take"
    $options = @()
    $w, $h = 1920, 1080
    if ($Preview) { $options = @('--preview'); $w, $h = 640, 360 }
    python -X utf8 "$film/scripts/reel.py" "$edit/day.json" $dir @options
    if ($LASTEXITCODE) { throw 'Reel compilation failed' }
    $t = Get-Content -Raw "$dir/timeline.json" | ConvertFrom-Json
    $path = "$dir/camera.json"
    $v = & $cli camera-path-validate --camera-path $path --fps $t.fps | ConvertFrom-Json
    if ($LASTEXITCODE -or !$v.ok -or $v.frames -ne $t.sourceFrames) { throw 'Invalid camera path or frame count' }
    & $cli record --map $map --camera-path $path --fps $t.fps --width $w --height $h --out "$dir/rushes/take.mp4"
    if ($LASTEXITCODE) { throw 'Recording failed; retain stderr' }
}
Shoot-Reel day-test -Preview
~~~

Review the beginning, middle, end and every transition. For low shots sample land and water. Check trees, roofs, clipping, debug lines, starts and subtitle margins. Camera validation does not check them. Use wide views for orientation, medium shots for movement and close-ups for people. Keep screen direction consistent. After revisions run `Shoot-Reel day-hd`. Previews cap at 12 fps and round handles, so do not reuse preview frame indices for final footage.

## 4. Conform, edit and verify

~~~powershell
$dir = "$edit/day-hd"
python -X utf8 "$film/scripts/conform.py" "$dir/rushes/take.mp4" "$dir/timeline.json" > "$dir/conform.json"
~~~

[conform.py](scripts/conform.py) searches for peak grayscale differences within four frames of each cut. `first`, `shift` and `available` describe the candidate cut, offset and usable duration. `sourceIn` preserves the planned in-point where possible. On exit 1 read `review` and inspect weak cuts frame by frame. `sourceIn: null` needs a shorter shot, a neighboring edit or a retake. Exit 2 signals invalid input or decoding failure. Confirm detected cuts visually.

Follow [post-production](references/post.md) to assemble a full `edl.json`, grade, title, score, mix, duck music under narration, subtitle and chapter the film. Review frames and waveforms on both sides of each join. Reshoot affected shots only.

~~~powershell
# Replace frame and chapter totals with the final EDL values including credits.
python -X utf8 "$film/scripts/verify.py" "$edit/final.mp4" --srt "$edit/master.srt" --frames 3342 --chapters 9 > "$edit/report.json"
if ($LASTEXITCODE) { throw 'Review report.json and correct the master' }
~~~

[verify.py](scripts/verify.py) counts decoded frames, checks H.264/yuv420p, stereo AAC at 48 kHz, track starts and durations, chapters and optional SRT timing. It measures final loudness and computes SHA-256. Defaults: `--size 1920x1080 --fps 24 --lufs -16 --peak -1` with 1 LU tolerance and dBTP peaks. Inspect sampled frames and listen to key passages. Automation cannot prove subtitles are burned in, names sound correct or shots work. State which checks remain.

Deliver `final.mp4`, `master.srt`, cover, report and `project.md` with sources, dramatization notes, credits, measurements and recut commands. Retain scripts, map versions, rushes, word boundaries, stems, ASS and EDL. For a new map include the full bundle and checksums. Keep project media, caches and credentials out of the Skill.
