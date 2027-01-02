# Raid Replay 2.1.0

Changes since 2.0.1 for SPT 5.0.x and EFT 1.3.5.1.48982.

## Free camera

Press **F1** during playback and open **Settings → Playback → Free camera layout**. Choose **AZERTY** to fly with **ZQSD**, descend with **A** and ascend with **E**. The choice carries over to FilmMaker and updates the on-screen controls. QWERTY remains the default.

## Food, drinks and medical items

Raid Replay now loads the animation controllers from your installed copy of EFT. The item animation drives the hands, fingers and moving parts of the item. New recordings save the animation state, variant and playback position when EFT exposes them.

For older recordings, the viewer estimates timing from the interval when the character held the item. The animation can differ from the original raid. If a controller is unavailable, the viewer falls back to the recorded pose and item model. Recording hand poses during item use can increase file size.

## Weapon contact

When a weapon presses against a wall or corner, the viewer uses the recorded contact strength and weapon angle to reproduce the movement. New recordings capture contact directly from the game. Results in older recordings depend on the data available.

## Replay stability

Character models now load one at a time. Pending loads finish cancellation before the next load starts. During playback, characters entering a crowded scene may take a little longer to appear.

## Bolt and slide movement

Replays sample the equipped weapon's EFT firing clip at the weapon's firing rate. If the same actor fires again sooner, playback fits the cycle into that shorter interval. Separate chambering clips retain their original timing. The precise delay before manual cycling is estimated. Movement depends on the clips and moving parts available on each model.

## Shot trails

Open **F1 → Settings → Playback → Shot trails**. Normal mode offers **Off**, **0.07 s** and **2.8 s**. Turning trails off keeps muzzle flashes, impacts and spent casings visible. Tactical mode has its own trail duration.

## Spent casings

Raid Replay listens for EFT to start casing physics and records position and rotation at the raid recording rate for up to 1.5 seconds per casing. A casing appears when the game ejects it, including delayed ejections. The viewer draws simplified models in four size categories. Shotgun hulls appear red and other cases appear brass-colored.

Watch and FilmMaker use the same recorded motion. Pause, scrub backward or export a clip to see the same trajectory. Tactical view hides casings. The viewer displays up to 128 at once. The recorder keeps up to 8,192 tracks per raid.

## Item animations

The viewer now looks up the original controller and full hand skeleton using the asset names stored in EFT bundles. This fixes a loading failure that could leave hands in a static pose while a character used a medical item. Injectors can load their individual models separately from the shared syringe controller. Playback falls back to saved hand poses when assets are unavailable.

## Compatibility and storage

Close the game and extract the BepInEx folder into your SPT 5.0.1 folder. Replace the plugin files and keep your archive and settings.

New raids with captured ejections include an optional cases.rr file alongside frames.rr. Keep it with the recording when moving a raid. Existing replays still open and can benefit from the item animation changes. They lack the ejection tracks needed to show spent casings.


# Raid Replay 2.0.1

Changes since 2.0.0 · SPT 5.0.1 · EFT 1.3.5.1.48982

## Fixed in issue #2

- Opening a second replay or entering a raid after playback could trigger `RenderStackInstance is already initialized`, distort the image and interfere with free camera controls. Replay scenes now leave the game's global render stack alone.
- Indoor checks could keep running after the replay map unloaded, causing repeated `IndoorTrigger.Check` errors in the next raid. Replay scenes no longer start these checks.

## Verification

Tested a Factory replay followed by a Factory raid in the same session with Terkoiz.Freecam 1.4.9 loaded. Neither error recurred.

## Updating

Close the game and extract the release archive into the game folder. Allow it to replace the previous plugin files. Keep your recordings, FilmMaker projects and settings.

Thanks to henry10167 for the detailed report.

---

# Raid Replay 2.0.0

Changes since 1.2.1 · SPT 5.0.1 · EFT 1.3.5.1.48982

## FilmMaker

- Added an experimental video editor to the raid archive. After the scene loads, click **Got it** or press **Enter** or **Esc** to dismiss the notice.
- Fly freely, follow a player, attach the camera to a weapon or use the player's point of view. **Orbit** and **Push in** create editable starter shots.
- Add camera keyframes, drag them to adjust timing, and change field of view and roll. Choose smooth movement, linear movement or a cut between shots. Check the camera path from above.
- Set clip boundaries, step through frames, change speed, loop the preview, and undo or redo edits.
- FilmMaker automatically saves one project per raid. A camera icon marks these recordings in the archive. Automatic cleanup skips them. Manually deleting a raid removes the project but leaves exported files intact.

## Video and audio

- **OBS** mode plays the selected range with the interface and cursor hidden. Start recording separately in OBS Studio.
- Export MP4 or PNG sequences frame by frame at 24, 30 or 60 fps. Landscape sizes range from 720p to 4K. Portrait and square presets are also available.
- Available raid sounds are mixed in stereo based on camera position and playback speed. PNG sequences can include a separate WAV file. Export continues without audio if no usable sounds are available.
- MP4 requires FFmpeg with libx264 and AAC. FFmpeg is not bundled. PNG export works without FFmpeg. Completed exports go to `BepInEx\RaidReplay\Films`.

## Movement and weapons

- Recordings now capture movement, viewing direction, stance and action commands. EFT's controllers handle animation transitions.
- Players can perform hand actions while sprinting. Improved reloads, magazine and chamber checks, grenade handling and throws.
- Fixed characters drifting away from their tactical markers and corrected weapon poses when switching between first and third person.
- Replay and FilmMaker now capture frames after Unity updates character meshes. This reduces visible hand and head lag during sharp turns.
- Improved how actions resume after seeking. Falls and 3D hit reviews preserve detailed poses when the recording includes them.

## Lighting, effects and diagnostics

- Replay and FilmMaker now use the EFT rendering profile for each map. Fixed excessively dark lighting in The Lab.
- Muzzle flashes use the weapon's EFT components and light settings. Bullet impacts use EFT effects for the surface hit.
- Added **Show report** to FilmMaker's **F1** help panel.

## Compatibility

Existing SPT 5 recordings open without conversion. Older replays may lack action commands or surface data, so movement and impacts can be approximate. Record a new raid for full detail. Weather, some effects and sound may differ from the live raid.

Back up new recordings before downgrading. SPT 4 recordings cannot be imported.

