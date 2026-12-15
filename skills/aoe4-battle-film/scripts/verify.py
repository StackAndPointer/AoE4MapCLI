"""Check a finished H.264/AAC film and optional UTF-8 SRT; print a JSON report."""
import argparse
from fractions import Fraction
import hashlib
import json
import math
from pathlib import Path
import re
import subprocess as sp


def timestamp(text):
    match = re.fullmatch(r"(\d{2,}):([0-5]\d):([0-5]\d),(\d{3})", text)
    if not match:
        raise ValueError(f"invalid SRT timestamp: {text}")
    h, m, s, ms = map(int, match.groups())
    return ((h * 60 + m) * 60 + s) * 1000 + ms


def check_srt(path, duration):
    blocks = re.split(r"\n[ \t]*\n+", path.read_text("utf-8-sig").strip())
    previous = 0
    for i, block in enumerate(blocks, 1):
        lines = block.splitlines()
        if len(lines) < 3 or lines[0].strip() != str(i) or not "".join(lines[2:]).strip():
            raise ValueError(f"missing index or text at SRT cue {i}")
        if any(re.match(r"\s*\d+:\d+:\d+,\d+\s*-->", line) for line in lines[2:]):
            raise ValueError(f"missing blank line after SRT cue {i}")
        start, end = map(timestamp, re.split(r"\s+-->\s+", lines[1].strip()))
        if not previous <= start < end <= round(duration * 1000):
            raise ValueError(f"overlap or out-of-range interval at SRT cue {i}")
        previous = end
    return len(blocks)


def loudness(path):
    result = sp.run(["ffmpeg", "-nostdin", "-hide_banner", "-nostats", "-xerror", "-i",
                     str(path), "-map", "0:a:0", "-af", "loudnorm=print_format=json",
                     "-f", "null", "-"], stderr=sp.PIPE, encoding="utf-8", errors="replace")
    if result.returncode:
        raise ValueError(result.stderr[-800:])
    start = result.stderr.rfind("{")
    data, _ = json.JSONDecoder().raw_decode(result.stderr[start:])
    values = [float(data[key]) for key in ("input_i", "input_tp")]
    if not all(map(math.isfinite, values)):
        raise ValueError("silent or unmeasurable audio")
    return values


def verify(args):
    path = args.video.resolve(strict=True)
    data = json.loads(sp.check_output(["ffprobe", "-v", "error", "-count_frames",
                                       "-show_streams", "-show_chapters", "-of", "json", str(path)]))
    video, = [s for s in data["streams"] if s["codec_type"] == "video" and not s["disposition"]["attached_pic"]]
    audio, = [s for s in data["streams"] if s["codec_type"] == "audio"]
    fps = Fraction(video["avg_frame_rate"])
    frames = int(video["nb_read_frames"])
    duration = float(video["duration"])
    size = f"{video['width']}x{video['height']}"
    chapters = data["chapters"]
    errors = []
    for name, actual, expected in [
        ("video codec", video["codec_name"], "h264"), ("pixel format", video["pix_fmt"], "yuv420p"),
        ("size", size, args.size), ("fps", fps, args.fps), ("frames", frames, args.frames),
        ("audio codec", audio["codec_name"], "aac"), ("channels", audio["channels"], 2),
        ("sample rate", audio["sample_rate"], "48000"), ("chapters", len(chapters), args.chapters)
    ]:
        if expected is not None and actual != expected:
            errors.append(f"{name}: expected {expected}, got {actual}")
    if abs(float(frames / fps) - duration) > 0.001 or int(video.get("nb_frames", frames)) != frames:
        errors.append("decoded frame count does not match stream metadata")
    if any(abs(float(s["start_time"])) > 0.001 for s in (audio, video)):
        errors.append("track does not start at zero")
    if abs(float(audio["duration"]) - duration) > 1 / fps:
        errors.append("audio and video differ by more than one frame")
    previous = 0
    for i, chapter in enumerate(chapters, 1):
        start, end = float(chapter["start_time"]), float(chapter["end_time"])
        if not previous <= start < end <= duration + 0.001:
            errors.append(f"overlap or out-of-range interval at chapter {i}")
        previous = end
    cues = check_srt(args.srt, duration) if args.srt else None
    integrated, peak = loudness(path)
    if abs(integrated - args.lufs) > 1 or peak > args.peak:
        errors.append(f"audio outside {args.lufs} +/-1 LUFS or above {args.peak} dBTP")
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    return {"ok": not errors, "file": str(path), "size": size, "fps": str(fps), "frames": frames,
            "seconds": duration, "chapters": len(chapters), "cues": cues, "lufs": integrated,
            "dBTP": peak, "sha256": digest, "errors": errors}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("video", type=Path)
    parser.add_argument("--srt", type=Path)
    parser.add_argument("--fps", type=Fraction, default=24)
    parser.add_argument("--size", default="1920x1080")
    parser.add_argument("--frames", type=int)
    parser.add_argument("--chapters", type=int)
    parser.add_argument("--lufs", type=float, default=-16)
    parser.add_argument("--peak", type=float, default=-1)
    try:
        result = verify(parser.parse_args())
    except (OSError, KeyError, ValueError, ZeroDivisionError, sp.CalledProcessError) as error:
        result = {"ok": False, "errors": [str(error)]}
    # Escape non-ASCII paths for Windows shells using a legacy console code page.
    print(json.dumps(result, indent=2))
    return 0 if result["ok"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
