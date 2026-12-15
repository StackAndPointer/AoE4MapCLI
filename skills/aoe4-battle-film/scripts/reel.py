"""Compile a shot list into one MapCLI cinematic path and a frame-based edit plan."""
import argparse
import json
import math
from pathlib import Path


def pose(value):
    if not isinstance(value, dict) or set(value) != {"eye", "target"}:
        raise ValueError("each pose needs eye and target")
    for point in value.values():
        if not (isinstance(point, list) and len(point) == 3 and
                all(type(x) in (int, float) and abs(x) <= 100000 for x in point)):
            raise ValueError("expected [X,Y,Z] within +/-100000")
    x, y, z = (a - b for a, b in zip(value["eye"], value["target"]))
    distance = math.hypot(x, y, z)
    if distance > 100000 or math.hypot(x, z) < max(0.01, 0.003 * distance):
        raise ValueError("invalid camera distance or vertical view")
    return value


def compile_reel(plan, preview):
    if not isinstance(plan, dict) or plan.keys() - {"fps", "handles", "shots"}:
        raise ValueError("expected fps, handles and shots")
    rate, padding, shots = plan.get("fps"), plan.get("handles", 0), plan.get("shots")
    if type(rate) is not int or not 1 <= rate <= 60:
        raise ValueError("fps must be an integer in 1..60")
    if type(padding) is not int or padding < 0 or not isinstance(shots, list) or not shots:
        raise ValueError("need non-negative integer handles and a non-empty shots array")
    fps = min(rate, 12) if preview else rate
    handles = round(padding * fps / rate)
    keys, rows, ids = [], [], set()
    source = edit = original = 0

    def key(frame, position, transition):
        # A cut at a recurring decimal must not round up past its sampling instant.
        seconds = (frame * 10**9 // fps) / 10**9
        item = {"time": seconds, **position}
        if keys:
            item["transition"] = transition
        keys.append(item)

    for shot in shots:
        if not isinstance(shot, dict) or shot.keys() - {"id", "note", "frames", "from", "to", "move"}:
            raise ValueError("unexpected shot fields")
        name, count, move = shot.get("id"), shot.get("frames"), shot.get("move", "linear")
        if not isinstance(name, str) or not name.strip() or name in ids:
            raise ValueError(f"missing or repeated shot id: {name!r}")
        ids.add(name)
        if type(count) is not int or count < 2 or move not in ("linear", "ease-in-out", "smooth"):
            raise ValueError(f"{name}: invalid frames or move")
        original += count
        # Round cumulative edit boundaries, not each shot independently.
        frames = round(original * fps / rate) - edit
        if frames < 2:
            raise ValueError(f"{name}: fewer than two frames at {fps} fps")
        start = pose(shot.get("from"))
        end = pose(shot.get("to", start))
        key(source, start, "cut")
        if handles:
            key(source + handles, start, "linear")
        key(source + handles + frames - 1, end, move)
        rows.append({"id": name, "cut": source, "sourceIn": source + handles,
                     "editIn": edit, "frames": frames})
        source += frames + 2 * handles
        edit += frames
    if len(keys) > 128 or source > min(21600, fps * 600):
        raise ValueError("split the reel: limit 128 keyframes, 21600 frames and 600 seconds")
    camera = {"schemaVersion": 1, "mode": "cinematic", "keyframes": keys,
              "holdSeconds": source / fps - keys[-1]["time"]}
    timeline = {"fps": fps, "sourceFrames": source, "editFrames": edit, "shots": rows}
    return camera, timeline


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("output", type=Path, help="new output directory")
    parser.add_argument("--preview", action="store_true", help="cap at 12 fps for scouting")
    args = parser.parse_args()
    try:
        camera, timeline = compile_reel(json.loads(args.plan.read_text("utf-8-sig")), args.preview)
        args.output.mkdir(parents=True)
        for name, data in (("camera", camera), ("timeline", timeline)):
            (args.output / f"{name}.json").write_text(
                json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        print(f"{timeline['fps']} fps: {timeline['sourceFrames']} source / {timeline['editFrames']} edit frames")
    except (ValueError, OverflowError, OSError) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
