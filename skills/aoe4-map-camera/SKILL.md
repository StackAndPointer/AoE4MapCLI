---
name: aoe4-map-camera
description: Render native 3D PNG previews and H.264 MP4 flythroughs of Age of Empires IV scenario bundles. Use for editor overlays, playable-area guides, before/after lighting comparisons, establishing shots, tracking, orbit, dolly, crane, easing, cuts, and formula-driven camera motion.
---

# AoE4 Map Camera

Run `./AoE4MapCLI.BridgeHost.exe` from the Windows game installation. Keep the complete source bundle in a dedicated directory. Write each output to a **new subdirectory** outside the bundle under an existing parent. The Bridge renders in a Windows graphics session without launching the editor window or game. `record` needs FFmpeg with `libx264` in the game directory, on PATH or specified with `--ffmpeg`. The MP4 is silent; no match, SCAR or mission scripts run.

~~~powershell
$cli = './AoE4MapCLI.BridgeHost.exe'
$work = (Resolve-Path (Read-Host 'Project directory containing maps, plans and previews')).Path
& $cli screenshot --map "$work/maps/china/china.scenario" --out "$work/previews/china-still/overview.png"
& $cli record --map "$work/maps/china/china.scenario" --out "$work/previews/china-hold/overview.mp4" --duration 4 --fps 30
& $cli camera-path-validate --camera-path "$work/plans/flythrough.json" --fps 30
& $cli record --map "$work/maps/china/china.scenario" --out "$work/previews/china-movie/flythrough.mp4" --camera-path "$work/plans/flythrough.json" --width 1920 --height 1080 --fps 30
~~~

Omit camera coordinates for an automatic overview. For a fixed shot pass `--eye=X,Y,Z --target=X,Y,Z` (Y is elevation) and `--duration` for video. Do not combine `--camera-path` with coordinates or duration. Video defaults to 1280x720 at 30 fps. Use even dimensions from 64 to 3840, 1-60 fps, 2-21,600 frames and at most 600 requested seconds.

## Native stills and comparisons

~~~powershell
& $cli screenshot --map "$work/maps/after/map.scenario" --overlay GridLines --guides playable,chunks --out "$work/previews/grid/map.png"
& $cli screenshot --map "$work/maps/before/map.scenario" '--eye=13,42,-51' '--target=0,4,2' --out "$work/previews/before/valley.png"
& $cli screenshot --map "$work/maps/after/map.scenario" '--eye=13,42,-51' '--target=0,4,2' --out "$work/previews/after/valley.png"
~~~

`--overlay` and `--guides` apply only to `screenshot`. Choose one overlay: `None`, `Grid`, `GridLines`, `Impass`, `MaterialMap`, `InteractivityMap`, `MetadataMap` or `AudioRegion`. Combine case-sensitive guides with commas: `playable,chunks,construction,markers,markerNames,proximity,paths,pathNames,waterFlow,flood`.

Start with a guided overview. For clean before/after close-ups match `eye`, `target` and resolution. Inspect ground, shore, lighting, shadows and occlusion. Check the JSON `origin`, `camera`, `overlay` and `guides` and open the PNG. Not every marker or name appears from every angle. Cross-check objects, settings and masks with the CLI.

## Function paths

Each of `eye` and `target` contains three numbers or math expressions. `t` is elapsed seconds from zero; `u` is normalized progress from 0 to 1. This shot accelerates the orbit while descending and tightening the radius, pans to the settlement and holds the final position for one second.

~~~json
{
  "schemaVersion": 1, "mode": "function", "duration": 10, "holdSeconds": 1,
  "eye": ["(550-380*u)*sin(2*pi*u*u)", "740-550*u+30*sin(2*pi*u)", "(550-380*u)*cos(2*pi*u*u)"],
  "target": ["138*u", "58-45*u", "144*u"]
}
~~~

- Operators: `+ - * / % ^` (`^` means exponentiation). Use parentheses for grouping. Constants: `pi`, `e`. Angles use radians. Functions: `sin cos tan asin acos atan atan2 sqrt abs exp log floor ceil min max pow`. `log` is natural.
- Piecewise example: `if(t < 2, 600, 600 - 8*(t-2)^2)`. Comparisons: `< <= > >= == !=`. Only the selected branch runs. Expressions are math only, up to 512 characters each. Validate at delivery fps to catch division by zero, out-of-range values, coincident points and near-vertical sight lines.
- For constant acceleration along X use `-200 + 30*t + 0.5*8*t^2` with other axes fixed. An angular curve like `2*pi*u*u` does not imply constant acceleration along a changing-radius path.

## Cinematic keyframes and transitions

Use 2-128 keyframes with strictly increasing `time` in seconds starting at 0. Eye and target interpolate independently. Put `transition` on the **destination** keyframe. `smooth` (default) shares tangents across spline segments, `ease-in-out` stops at both ends, `linear` moves at constant speed and `cut` holds the previous view until arrival. Repeat a pose to pause or add `holdSeconds` at the end.

~~~json
{"schemaVersion":1,"mode":"cinematic","holdSeconds":1,"keyframes":[
  {"time":0,"eye":[0,910,276],"target":[0,58,0]},
  {"time":2,"eye":[-320,620,195],"target":[-70,45,35]},
  {"time":5,"eye":[-380,415,-75],"target":[-12,20,55]},
  {"time":6,"eye":[208,85,208],"target":[138,13,144],"transition":"cut"},
  {"time":8,"eye":[185,58,198],"target":[138,13,144],"transition":"ease-in-out"}
]}
~~~

For orbits place a keyframe every 45-90 degrees to avoid crossing the target. Move the target for tracking or hold the eye fixed for a pan. `timed` uses only linear interpolation and rejects `transition`.

## Kinematic segments

On the **destination** keyframe specify `speed` (initial world units per second) and `acceleration` (units per second squared, possibly negative). Omit `time`; displacement determines arrival. Segments do not inherit speed. For continuity start the next one at `sqrt(v²+2ad)`. Use cinematic or function mode for pans and curves.

~~~json
{"schemaVersion":1,"mode":"kinematic","holdSeconds":0.5,"keyframes":[
  {"eye":[-360,395,-335],"target":[0,8,0]},
  {"eye":[-220,285,-230],"target":[80,18,50],"speed":40,"acceleration":25},
  {"eye":[-120,220,-130],"target":[138,13,144],"speed":107.5,"acceleration":-20}
]}
~~~

## Review the footage

1. Preview at 640x360 and 12 fps. `camera-path-validate` needs no map and does not check collisions. Sample land and water for low shots. The default Bridge lens has no CLI controls for focal length, roll, motion blur or audio.
2. Read stdout JSON: `path` is the output and `duration` rounds up to a whole frame. Frames sample at their start. Set `holdSeconds` to at least one frame to guarantee a view of the endpoint. `keyframeTimes` lists arrival times; function paths have no keyframes.
3. Verify dimensions, frame count and H.264 with ffprobe. Inspect frames at the beginning, during moves, on both sides of cuts and at the end, especially when video playback is unavailable.

~~~powershell
ffprobe -v error -select_streams v:0 -show_streams "$work/previews/china-movie/flythrough.mp4"
ffmpeg -ss 3 -i "$work/previews/china-movie/flythrough.mp4" -frames:v 1 "$work/previews/review-t3.png"
~~~
