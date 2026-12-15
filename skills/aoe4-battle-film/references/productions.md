# Two production approaches

These counts describe staged films, not historical troop strengths or recommended shot lengths. Reuse the method, not the coordinates.

## Diaoyu Fortress: reuse the map and change the scene

1. Start at the confluence of three rivers. Move up to the fortress, follow its walls to the dock and show fields, water storage and residents. Return to the same stretch of river at the end.
2. The siege copy added 226 figures and ten tents. The mountain road carried 98 figures in three groups, four or five abreast. A foreground figure, a line disappearing around a bend and a distant camp gave depth. Adjust orientation and gaps before adding more people.
3. Reposition 74 figures for night. Remove the camp and its occupants for the departure scene. Keep a matching angle for comparison. The original 63 files retained their hashes. Grading can suggest night but cannot change staging.
4. Leave the cause of Mongke's death open. Avoid unverified calendar conversions. Replace difficult spoken titles with on-screen captions where appropriate. The edit used 38 narration lines and 40 subtitle cues; the counts need not match.

Four reels supplied 357 seconds of rushes, edited into 50 excerpts plus credits. Active picture: 1920x864. Delivery: 1920x1080 at 24 fps, 4,740 frames (197.5 seconds), ten chapters. Final AAC: -16.04 LUFS, -1.28 dBTP.

## Heshangyuan: build a new map and reshoot by shot ID

1. Start with a blank Campaign map. Follow supplies from the river through the village to the hillside camp. Use the same geography for the backstory, October return and night scenes. End on the empty mountain road looking back at the village.
2. The five-gate version had 17 wall splines, eight roads and 80 directly placed buildings. Inspect each gate's orientation, wall endpoints, road control points and infantry mask. Check joints from an oblique close-up and verify that buildings do not overlap. This checks the scene, not in-game gates or navigation.
3. The staged groups contained 221 and 230 figures and props, including villagers. On the eastern road, split 84 figures into three groups and narrow the rows from five to four to three. Estimate columns by dividing usable width by measured spacing and rounding down. Review crowding overhead and occlusion from ground level.
4. Use decorative trees without debug lines and remove start markers only on filming copies. Record day, night and empty-road reels. After adding two gates and a branch road, replace only the affected shots. Check neighboring shots for inconsistent gate counts.
5. In three reels, 26 internal cuts arrived one frame late and each last shot was one frame short. Do not assume the same shift elsewhere. Leave handles on both ends and review low-contrast cuts manually. Never borrow the next shot's first frame.

Active picture: 1920x840. Delivery: 1920x1080 at 24 fps, 3,342 frames (139.25 seconds), nine chapters including eight seconds of credits. 28 narration lines and 28 subtitle cues. Final AAC: -16.04 LUFS, -1.72 dBTP.

## Importing an existing edit

Compare a non-opening shot against the finished film. The first production used `at` for edit-in, `start` for source offset and `frames` for duration. The second used `start` for edit-in, `offset` for source offset and `length` in seconds. Convert each reel to a frame-based `timeline.json` at its own frame rate before using `conform.py`.
