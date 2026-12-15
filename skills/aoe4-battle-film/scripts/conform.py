"""Find candidate hard cuts near a reel.py timeline's planned frame numbers."""
import argparse
from fractions import Fraction
import json
from pathlib import Path
import subprocess as sp


def differences(video, wanted, total):
    cmd = ["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-i", str(video),
           "-map", "0:v:0", "-vf", "scale=160:90:flags=area", "-pix_fmt", "gray",
           "-fps_mode", "passthrough", "-f", "rawvideo", "-"]
    scores = {}
    size = 160 * 90
    with sp.Popen(cmd, stdout=sp.PIPE) as process:
        previous = None
        for i in range(total):
            frame = process.stdout.read(size)
            if len(frame) != size:
                raise ValueError(f"expected {total} frames, stopped at {i}")
            if i in wanted:
                scores[i] = sum(abs(x - y) for x, y in zip(frame, previous)) / size
            previous = frame
        if process.stdout.read(1):
            process.kill()
            raise ValueError(f"more than {total} frames in reel")
        if process.wait():
            raise ValueError("FFmpeg decode failed")
    return scores


def conform(video, timeline):
    fps = sp.check_output(["ffprobe", "-v", "error", "-select_streams", "v:0",
                           "-show_entries", "stream=avg_frame_rate", "-of", "csv=p=0",
                           str(video)], text=True).strip()
    if Fraction(fps) != timeline["fps"]:
        raise ValueError("frame rate does not match timeline")
    shots, total = timeline["shots"], timeline["sourceFrames"]
    marks = [row["cut"] for row in shots] + [total]
    if marks[0] != 0 or any(a >= b for a, b in zip(marks, marks[1:])):
        raise ValueError("expected increasing cuts from zero")
    # Keep search windows disjoint, even on unusually short shots.
    windows = [range(max(b - 4, (a + b) // 2 + 1), min(b + 5, (b + c + 1) // 2))
               for a, b, c in zip(marks, marks[1:], marks[2:])]
    scores = differences(video, {n for window in windows for n in window}, total)
    starts, review = [0], []
    for i, window in enumerate(windows, 1):
        best, *others = sorted(window, key=scores.get, reverse=True)
        if scores[best] < 8 or not others or scores[best] < 1.5 * scores[others[0]]:
            review.append(f"{shots[i]['id']}: weak or ambiguous cut near frame {marks[i]}")
            best = marks[i]
        starts.append(best)
    starts.append(total)
    rows = []
    for row, first, end in zip(shots, starts, starts[1:]):
        last_in = end - row["frames"]
        source_in = min(max(first, row["sourceIn"]), last_in)
        if last_in < first:
            source_in = None
            review.append(f"{row['id']}: short by {first - last_in} frames")
        rows.append({**row, "first": first, "shift": first - row["cut"],
                     "available": end - first, "sourceIn": source_in})
    return {**timeline, "shots": rows, "review": review}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("video", type=Path)
    parser.add_argument("timeline", type=Path)
    args = parser.parse_args()
    try:
        result = conform(args.video.resolve(), json.loads(args.timeline.read_text("utf-8-sig")))
    except (OSError, ValueError, KeyError, TypeError, sp.CalledProcessError) as error:
        parser.error(str(error))
    # Escape non-ASCII paths for Windows shells using a legacy console code page.
    print(json.dumps(result, indent=2))
    return 1 if result["review"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
