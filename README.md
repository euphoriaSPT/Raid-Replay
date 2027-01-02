# Raid Replay 2.1.0

Raid Replay automatically records your single-player raids in SPT. Watch a firefight from another player's perspective, inspect the shot that ended it, or use **FilmMaker** to turn the encounter into a video.

**Windows · SPT 5.0.1 · EFT 1.3.5.1.48982 · BepInEx 6 IL2CPP**

[Changelog](CHANGELOG.md) · [FilmMaker guide](docs/FilmMaker.md) · [Reporting a problem](docs/Diagnostics.txt)

## Install or update

1. Close the game and download `RaidReplay-2.1.0-SPT-5.0.1.7z` from the release page.
2. Extract the archive's `BepInEx` folder into your SPT folder, alongside `EscapeFromTarkov.exe`. When updating, replace the plugin files and keep your recordings and settings.
3. Check that the plugin is at `BepInEx\plugins\RaidReplay\RaidReplay.dll`, then launch SPT.

Existing SPT 5 recordings open without conversion. Record a new raid to capture the additional weapon actions and impact details introduced in 2.0.0. SPT 4 recordings cannot be imported.

## New in 2.1.0

The viewer uses EFT animations for food, drinks and medical items. Bolt and slide movement follows the firing rate. New raids capture additional data for weapon contact near walls.

Press **F1 → Settings → Playback** to choose **AZERTY** for the free camera or set **Shot trails → Normal mode → Off** to hide trajectory lines. AZERTY uses **ZQSD** for movement and **A/E** for down and up.

## Your first replay

Recording is on by default. Finish a raid, return to the main menu and click the **camera icon next to Play**. Select a recording in **Raid Archive**.

| Open | What you can do |
| --- | --- |
| **Watch** | Fly around the map, follow a grenade or switch to another player's first-person view. Pause, change speed or step through the action frame by frame. |
| **Gear** | Inspect the equipment you brought into the raid, including the items inside containers. |
| **3D Hits** | Filter hits dealt or received. Rotate the scene to check the impact point, incoming direction, damage, ammunition and penetration. |
| **FilmMaker** | Set a camera path, trim the clip and export it as a video or a sequence of images. |

**Looking for a particular fight?** Click a kill marker during playback to jump back two seconds before the kill. Turn on **Tactical** to see shot paths and where players were looking. You can also switch between normal, night vision and thermal views.

Press **F1** during playback to see the controls and open settings. You can adjust the interface scale and keep shot trails visible longer in normal and tactical views.

## Make a clip with FilmMaker

FilmMaker is experimental. You may encounter bugs, and some lighting, weather, effects and sounds can differ from the live raid.

1. Open **FilmMaker** and click **Got it** after the scene loads.
2. In an empty project, select an actor and a moment on the timeline. Open **Keys** and choose **Orbit** or **Push in**.
3. Press **Space** to preview the shot. Drag the diamonds on the timeline to adjust the timing.
4. Choose **Export** to save an MP4 or a PNG sequence at 24, 30 or 60 fps, up to 4K. To capture the clip yourself, select **OBS** and start recording in OBS Studio.

**MP4 requires FFmpeg** with libx264 and AAC. Place `ffmpeg.exe` next to `RaidReplay.dll` or add it to your system PATH and restart the launcher and game. FFmpeg is not included. PNG export works without it.

See the [FilmMaker guide](docs/FilmMaker.md) for camera controls, keyframes, audio and export settings.

## Recordings and storage

In the archive settings, you can turn recording on or off, choose **20, 30 or 60 Hz** and set a recording limit. Higher rates capture more detail and use more disk space. Changes to the recording rate apply to the next raid.

| Content | Location relative to the SPT folder |
| --- | --- |
| Raid recordings | `BepInEx\RaidReplay\Raids` |
| FilmMaker project | `film.json` next to the recording's `raid.json` |
| Exported clips | `BepInEx\RaidReplay\Films` |

Automatic cleanup skips favorites and raids with FilmMaker projects. These recordings do not count toward the limit. **Manually deleting a raid also deletes its project.** Exported clips stay in the Films folder.

## Troubleshooting

- **No recordings appear.** Check that recording is enabled in the archive settings, then finish a new raid.
- **MP4 export fails.** Check the FFmpeg location and available disk space. Try a short PNG export to test the camera path independently of FFmpeg.
- **Something looks wrong.** In a replay, press **F1** and choose **Settings → Show report**. In FilmMaker, choose **F1 → Show report**. Follow the [diagnostic instructions](docs/Diagnostics.txt) before sharing a report.

## Build from source

Use PowerShell 7 and the .NET 10 SDK. The test suite also requires Node.js. Launch your local SPT 5.0.1 installation once so BepInEx generates the interop assemblies, then close the game. The repository does not include game files.

From the repository root, set `SPT_GAME` to the folder containing `EscapeFromTarkov.exe` and run the build and tests.

```powershell
$env:SPT_GAME = 'C:\Games\SPT'
pwsh -File ./Build.ps1 -Test
```

The build produces `dist\RaidReplay.dll`. To run the checks and copy the DLL into the selected SPT installation, run `pwsh -File ./Build.ps1 -Install` with the game closed.

### Optional checks

Set **UNITY_EDITOR** to Unity.exe and **SPT_GAME** to your SPT folder. Run **pwsh -File ./tests/TestItemAnimation.ps1** to check playback and seeking for four EFT items in Unity.

| Command | Requirements and purpose |
| --- | --- |
| `pwsh -File ./tests/FilmExport.ps1` | Tests video and audio export. Put both `ffmpeg.exe` and `ffprobe.exe` on PATH. |
| `pwsh -File ./tests/TestUnityOrigin.ps1` | Checks character positioning in an isolated Unity project. Set `UNITY_EDITOR` to the full path of `Unity.exe` and keep `SPT_GAME` set. |
| `pwsh -File ./tests/TestRenderTiming.ps1` | Checks render timing in an isolated Unity project. Uses the same `UNITY_EDITOR` setting. |

The Unity scripts create temporary projects under `obj`.

## Credits

The controls use [Lucide icons](assets/Lucide-LICENSE.txt).



