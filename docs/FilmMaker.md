# FilmMaker for Raid Replay 2.1.0

**FilmMaker is experimental.** The editor is still in development. You may encounter bugs, and some parts of a replay can look or sound different from the live raid.

## Make your first shot

1. Open **Raid Archive** from the camera icon next to **Play**. Select a raid and click **FilmMaker** next to **3D Hits**. Choose **Watch** instead if you only want to play the replay.
2. When the scene loads, click **Got it** or press **Enter** or **Esc** to dismiss the notice.
3. Pick a moment on the timeline and select a visible player in **Actors**. Open **Keys**.
4. In a project with no keyframes, choose **Orbit** for a move around the player lasting up to five seconds, or **Push in** to move closer over up to three seconds. FilmMaker adds editable keyframes and sets the clip range.
5. Press **Space** to preview. The camera can pass through walls. In tight spaces, press **Tab** to check the path from above and move any keyframes that take the camera through scenery.

If the presets are unavailable, check that the project has no keys, your actor is visible and the playhead is inside the clip with at least 0.2 seconds left.

## Build a camera path

Pause at the start of your shot. Choose a camera mount, position the camera and press **K** to save the first keyframe. Move forward on the timeline, set the next angle and press **K** again.

**Save the angle before you move the playhead.** Once you have keyframes, seeking or starting playback returns the camera to its saved path. Press **K** at an existing keyframe to replace it.

### Camera mounts

Each keyframe stores its own mount.

| Mount | How the camera moves |
| --- | --- |
| **Free** | Position the camera anywhere in the scene. |
| **Body** | Follow the selected player. Click a player in the scene or select one in **Actors**. |
| **Weapon** | Follow the weapon's orientation, including roll. If only two weapon points are available, the editor uses them to estimate the direction. |
| **POV** | Start with the player's recorded viewing angle at the moment you select this mount. |

The top view shows a mounted camera's path relative to the player's current pose. If the player becomes unavailable, FilmMaker uses the world position and angle saved in the keyframe. The grid and path appear only in the editor.

### Transitions and timing

Choose **Smooth** for an eased move or **Linear** for linear interpolation between camera positions. **Cut** holds the current view until the next keyframe, then switches instantly.

Drag a diamond on the timeline to change when the camera reaches a keyframe. Click the ruler or an event to seek, scroll to zoom, or drag an empty part of the camera track to pan. Set the clip boundaries with **I** and **O**. Choose **Full raid** to reset them.

## Controls

| Input | Action |
| --- | --- |
| Hold right mouse button and move the mouse | Look around. |
| **WASD** and **Q/E** (QWERTY) or **ZQSD** and **A/E** (AZERTY) | Fly horizontally, down and up. Hold left **Shift** to speed up or left **Alt** to slow down. |
| Scroll over the preview | Adjust the field of view. Use the right panel for yaw, pitch and roll. |
| Click a player | Follow that player. Switch to **Weapon** or **POV** in the right panel. |
| **Tab** | Toggle top view. Drag a keyframe to move it horizontally, drag the background to pan, or scroll to zoom. |
| **K** / **Delete** | Add or replace a keyframe / remove the current keyframe. |
| **Left arrow** / **Right arrow** | Go to the previous or next keyframe. |
| **Comma** / **Period** | Step backward or forward by one output frame. |
| **I** / **O** | Set the start or end of the clip. |
| **Home** / **End** | Jump to the start or end of the clip. |
| **Ctrl+Z** / **Ctrl+Y** | Undo or redo an edit in the current session. |
| **Space** | Play or pause. |
| **M** | Toggle preview sound. |
| **H** | Hide or show the interface. |
| **F1** | Open help and access **Show report**. |
| **Esc** | Go back, leave OBS mode or cancel an unfinished export. |

## Record with OBS

Choose **OBS** to play the selected range from the beginning with the interface and cursor hidden. Start recording separately in OBS Studio. Press **Esc** to return to the editor.

If live playback stutters, use **Export**. FilmMaker renders each frame individually, so a slow render takes longer to finish but preserves the clip's intended duration.

## Export a clip

Set the playback speed on the bottom panel, then open **Export**. Select **24, 30 or 60 fps** and a frame size.

| Format | Available sizes |
| --- | --- |
| Landscape | 1280 × 720, 1920 × 1080, 2560 × 1440, 3840 × 2160 |
| Portrait | 1080 × 1920 |
| Square | 1080 × 1080 |

FilmMaker calculates each frame's time from the clip start, output frame number and playback speed. It interpolates between recorded poses. A higher output frame rate cannot recover details that the original recording missed.

### MP4

Use an FFmpeg build with **libx264** and **AAC**. FFmpeg is not bundled. Place `ffmpeg.exe` next to `BepInEx\plugins\RaidReplay\RaidReplay.dll` or add it to PATH. Restart both the launcher and the game after changing PATH.

Leave enough space for a temporary WAV file and a second copy of the video while FilmMaker adds audio.

### PNG sequence

Use PNG for lossless frames or to export without FFmpeg. If sound is available, FilmMaker also writes `audio.wav`. Check free disk space before exporting a long sequence.

### Sound and output

FilmMaker mixes available raid sounds in stereo using the camera position and playback speed. Desktop volume and the **M** preview toggle do not affect the export. The editor skips unsupported and streamed clips. If no usable sounds are available, the export finishes without audio.

Find completed exports in `BepInEx\RaidReplay\Films`. The progress counter tracks frames received by the writer. Allow time for the file to finish after the final frame. Press **Esc** to cancel an unfinished export.

## Projects and recordings

Each raid has one project, stored in `film.json` next to `raid.json`. FilmMaker automatically saves keyframes, clip boundaries, speed, format and resolution.

A camera icon marks raids with projects in the archive. Automatic cleanup skips them. **Deleting a raid manually also deletes its project.** Completed exports remain in the Films folder.

## Lighting and replay accuracy

Preview, OBS mode and export use the EFT map's rendering profile, the game's RenderStack and its first-person camera type. Factory uses `FactoryStaticSky`. FilmMaker does not add a separate sky, extra lights or custom shadow correction. Export an older project again to apply the updated rendering.

The editor passes camera settings to EFT's effects and applies recorded sun data when available. Older recordings use the map defaults. FilmMaker reports an error if it cannot load the rendering profile.

Replay playback runs without a live raid or weather simulation. The sky, weather and effects that depend on previous frames can vary. Movement data drives active players, while falls and hit analysis use detailed poses when available. Existing SPT 5 recordings open without conversion, but updating the mod cannot add missing data.

If a shot looks wrong, pause at the affected moment and open **F1 → Show report**. See [Reporting a problem](Diagnostics.txt) for the files to include.



