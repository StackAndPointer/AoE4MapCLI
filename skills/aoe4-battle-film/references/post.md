# Sound and editing

## Microsoft cloud Mandarin narration

1. Store `id`, `caption`, `spoken`, `voice`, `rate` and `pitch` for each line. Keep names spelled correctly in captions. Adjust pronunciation or how years are read only in the spoken script. Test a difficult passage before synthesizing the rest.
2. Use a service the user has authorized. Submit only text and synthesis parameters. The examples use an optional `edge_tts` client with word boundaries. Check that the installed client supports the API. Never bundle credentials or invent timestamps when the service is unavailable.
3. In a per-line loop, let `folder` be a dedicated cache directory and `spoken` the pronunciation text. Use temporary files. Promote them only after decoding the audio and checking that word marks exist and fit within the duration. Retry failed lines individually.

```python
import hashlib, json
import edge_tts

voice, rate, pitch = "zh-CN-YunxiNeural", "-6%", "-5Hz"
key = hashlib.sha256(json.dumps([spoken, voice, rate, pitch, "WordBoundary"]).encode()).hexdigest()[:16]
audio, words = folder / f"{key}.part.mp3", folder / f"{key}.part.jsonl"
edge_tts.Communicate(spoken, voice, rate=rate, pitch=pitch, boundary="WordBoundary").save_sync(
    str(audio), str(words))
marks = [json.loads(line) for line in words.read_text("utf-8").splitlines()]
marks = [m for m in marks if m["type"] == "WordBoundary"]
first = marks[0]["offset"] / 10_000_000
last = (marks[-1]["offset"] + marks[-1]["duration"]) / 10_000_000
```

Keep `first`, `last` and the duration measured by ffprobe. Leave space to breathe. Caption-only corrections need no new audio. Changes to voice, rate or spoken text require fresh timing and review of affected shots.

## Picture and timing

- Use one master frame rate. Record zero-based `id`, `reel`, `sourceIn`, `frames`, `editIn` and the actual audio in-point for each shot. Convert reel positions to master positions. Recalculate after changes, including dissolves and credits. Test a middle shot before batch processing.
- At normal speed, master word time = audio edit-in + word time - audio source-in. One production led the first word by 45 ms and held 330 ms after the last. Adjust for neighboring cues and reading speed. Round UTF-8 SRT to milliseconds and ASS to centiseconds only at export. Separate captions and titles.
- Inspect adjacent frames, then half a second on each side. Trim by frame with `trim=start_frame=132:end_frame=228,setpts=PTS-STARTPTS`. Match dimensions, frame rate, encoder settings and time base before joining with the concat demuxer and `-c copy`. Avoid stream-copy cuts between keyframes. Invalidate caches after source, trim, grade or crop changes.
- Compare day, dusk and night frames. Retain shadow detail. Crop proportionally or letterbox to 1920x1080. Keep titles brief and leave time for credits. Offset overlays using `setpts=PTS-STARTPTS+T/TB` with T replaced by seconds. Burn ASS last. Check missing glyphs, wrapping and clipping.

## Music and mixing

- Identify the desired mood and confirm permission for the intended use and edits. Record track, author, source, license, changes and required credit. The case studies used excerpts of Scott Buckley's *Passage Of Time* and *Juggernaut*, credited under CC BY 4.0. Recheck permissions before reuse. Music credits do not cover fonts or footage.
- Native captures are silent. Keep separate 48 kHz narration, score, ambience and effects tracks. Lead with a sound such as water or footsteps. Use short fades of about 30 ms at joins and let continuous ambience bridge shots.
- Duck music smoothly under speech. Keep 24-bit WAV stems and a stereo master. Use two-pass loudness processing with room for AAC peaks. Measure the finished MP4 using `verify.py`. Correct the master rather than repeatedly transcoding AAC.

## Review

Generate chapters from the final edit. Inspect the opening, ending, turns, darkest shots, every join, difficult names and credits. For example, examine the frames around frame 120 and listen against the waveform:

```powershell
ffmpeg -n -v error -i final.mp4 -vf "select='between(n,119,121)'" -fps_mode passthrough check-%02d.png
```

Without audio playback, report waveform, timing, loudness and peak checks separately from listening. Reuse the clean master for title or subtitle changes. Recompute subtitle and chapter timing after moving sound or changing shot lengths.
