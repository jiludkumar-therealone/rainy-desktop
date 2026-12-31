# Rainy Desktop

A Windows x64 Direct3D 11 screensaver. Rain falls across a single snapshot, beads on window frames and drips down their borders. A refracting pool rises to 69% of the screen over 75 seconds. Rain, waves and sound continue at the final level until you exit.

[Watch normal rain (76 s)](Preview/v2-rain.mp4) · [Watch Storm Mode with lightning and thunder (38 s)](Preview/v2-storm.mp4) · [View the unscaled detail](Preview/v2-closeup.png)

![Normal rain at 54 seconds with splashes above submerged file names](Preview/v2-closeup.png)

Normal rain keeps the original splash and wave simulation. Calmer refraction makes submerged text easier to read. Two independent checkboxes in **Settings** add weather effects. Both start off.

- **Storm Mode** doubles the rain arrival rate on a 16:9 desktop. Drops fall 24% faster, with stronger wind, more spray and a denser sound. The backdrop gradually cools and darkens. As the water covers the bottom taskbar, Start, app icons and the clock can detach and drift upward.
- **Lightning flashes** adds occasional cool, diffuse double pulses across the desktop and through the water. There are no bolts. A quiet thunder roll follows each flash by about 1.4 simulation seconds. **Mute all sounds** silences live rain, splashes and thunder.

## Try it

Choose either command for a silent windowed preview on the synthetic desktop from the project directory.

```powershell
.\Test-Windowed.bat --image Sample-ui.png --seed 28 --no-storm --no-lightning --mute
.\Test-Windowed.bat --image Sample-ui.png --seed 28 --storm --lightning --mute
```

Press **Esc** to close the window. Omit `--mute` for procedural stereo rain. Without `--image`, the live window and full-screen saver use a single in-memory capture of the primary display. Anything visible at launch remains part of the scene. Full-screen mode exits on a key, mouse click, wheel, significant pointer motion, focus loss or session lock.

Offline outputs use the embedded synthetic **Sample.png** by default. They do not capture the screen, open an audio device or read saved settings. The Windows preview pane is also silent and defaults to the embedded sample.

## Build and verify

Use 64-bit Windows with .NET Framework 4.x, Direct3D 11 and the system `d3dcompiler_47.dll`. The renderer tries hardware first and falls back to WARP software rendering. No NuGet packages, additional SDKs or third-party runtime libraries are required.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Render.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Test-Render.ps1 -Video
```

The build invokes `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`, embeds `Rain.hlsl` and `Sample.png`, then makes a byte-identical `RainyDesktop.exe` from `RainyDesktop.scr`. Each binary is standalone. The scripts leave Windows screensaver settings unchanged.

The test script uses both supplied 1920×1080 samples. It checks binary equality and exercises settings in a temporary directory, including legacy files and all four weather combinations. It checks image contrast, crest position, rising water, spray, crowns, ledge hits and trickles. It compares normal physics counters with the v1 reports when available. It also checks seeded seeks, raw BGRA against PNG, storm intensity, upward taskbar movement, flash brightness above and below water, delayed thunder, stereo separation and the rain envelope. It rewrites only v2 previews and reports.

Only `-Video` needs FFmpeg. It searches PATH and the WinGet Gyan.FFmpeg package directory. Each stream is paired with a procedural WAV using the same scene, seed and clock. Both MP4s use Sample-ui.png, seed 28, 1280×720 at 30 fps, H.264 yuv420p and 48 kHz stereo AAC. The script checks the size limit and verifies stream formats when FFprobe is alongside FFmpeg.

| Demo | Length | Rise time | Frames | Bytes |
| --- | ---: | ---: | ---: | ---: |
| [Normal](Preview/v2-rain.mp4) | 76 s | 75 s | 2,280 | 19,852,206 |
| [Storm and lightning](Preview/v2-storm.mp4) | 38 s | 36 s | 1,140 | 16,823,549 |

## Controls and command line

The EXE and SCR accept the same switches. Run without arguments to open settings. **Save** writes duration in seconds, mute state, Storm Mode and Lightning flashes on four successive lines in `%LOCALAPPDATA%\RainyDesktop\settings.txt`. Existing two-line files keep their duration and mute state. **Defaults** restores a 75-second rise, sound on and both weather options off. Command-line overrides last for one run.

| Option | Behavior |
| --- | --- |
| `/c`, `/c:HWND` | Open settings, optionally owned by the supplied decimal window handle. |
| `/s` | Run full screen on the primary display. |
| `/p HWND`, `/p:HWND` | Attach to the supplied preview window at triple speed. |
| `--windowed` | Run in a resizable window. |
| `--image FILE` | Use a supplied image as the scene. |
| `--seed N` | Choose a signed integer seed. Offline default is 28. Live runs vary by launch. |
| `--duration N` | Set rise time from 20 to 150 seconds. |
| `--time-scale F` | Multiply simulation time by 0.01 to 100. Use a decimal point. |
| `--mute` | Disable live audio. Explicit WAV export still synthesizes audio. |
| `--storm`, `--no-storm` | Enable or disable Storm Mode. |
| `--lightning`, `--no-lightning` | Enable or disable flashes and their associated thunder independently of Storm Mode. |
| `--screenshot-at S FILE.png` | Render a timestamp in seconds. Repeat in any order. |
| `--benchmark FILE.txt` | Time 180 offscreen frames and include counters for requested screenshots. |
| `--export-audio S FILE.wav` | Write S seconds of 48 kHz stereo 16-bit PCM. |
| `--frames FPS S` | Write raw BGRA frames to binary stdout at 1–120 fps for S seconds. Width is 1280 with aspect-preserving even height. |

Screenshots use source dimensions unless combined with `--frames`, in which case they use the stream dimensions. For binary output on Windows PowerShell, use the process stream as shown in `Test-Render.ps1`. Text pipelines can corrupt raw frames.

```powershell
.\RainyDesktop.exe --image Sample-ui.png --seed 28 --screenshot-at 45 rain.png --benchmark timing.txt
.\RainyDesktop.exe --image Sample-ui.png --seed 28 --storm --lightning --screenshot-at 44 flash.png --screenshot-at 45 storm.png
.\RainyDesktop.exe --seed 28 --image Sample-ui.png --export-audio 76 rain.wav
```

## Simulation and rendering

- **Contours.cs** takes the strongest color-channel Sobel gradient and tracks long, nearly axis-aligned ridges. It filters short text strokes and keeps lower-contrast shelves. Detection works from pixels alone, so wallpaper features can also catch rain.
- **Taskbar.cs** looks for a horizontal edge across most of the bottom of the snapshot. It groups contrasting pixels into up to eight cutouts. The shader interpolates between neighboring pixels on each row to fill the gaps. Detection is approximate. Hidden, transparent or unusually arranged taskbars may yield fewer or no cutouts. Only the captured image moves.
- **Simulation.cs** sweeps layered streaks along a seeded wind direction at 60 Hz. Ledge collisions throw smaller droplets under gravity and leave a wet film. Clinging beads can run along nearby vertical edges. Water impacts excite a 640-node damped wave, short-lived foam, crowns and returning spray.
- **Renderer.cs** binds D3D11 and DXGI directly. **Rain.hlsl** composites floating elements before refraction. Transmitted current displacement is 36% of v1 at the surface and settles to 21% at depth. The sharper local wave offset contributes 14% of its original displacement. Reflections keep the original motion, alongside depth absorption, caustics, a bright meniscus and foam. Droplets are oriented quads.
- **Sound.cs** filters independent and shared noise for stereo rainfall. Selected impacts excite panned ticks, rising bubble tones and splash tails. Water sounds gain strength as the level rises. Thunder uses low-frequency filtered noise on the same seeded schedule as the flashes. Live playback uses waveOut and continues silently if no device opens.

The simulation advances to whole physics ticks. A backward seek resets the seed and replays the same steps. Rendering never advances the random stream. Pixel comparisons are intended for the same image, settings, output dimensions and GPU environment. Different drivers may round shader results differently.

## Preview gallery

| Synthetic desktop | 5 s | 20 s | 45 s | 75 s |
| --- | --- | --- | --- | --- |
| Sample | [5 s](Preview/v2-sample-05s.png) | [20 s](Preview/v2-sample-20s.png) | [45 s](Preview/v2-sample-45s.png) | [Full](Preview/v2-sample-full.png) |
| Sample UI | [5 s](Preview/v2-ui-05s.png) | [20 s](Preview/v2-ui-20s.png) | [45 s](Preview/v2-ui-45s.png) | [Full](Preview/v2-ui-full.png) |
| Sample UI with storm and lightning | [5 s](Preview/v2-storm-05s.png) | [20 s](Preview/v2-storm-20s.png) | [45 s](Preview/v2-storm-45s.png) | [Full](Preview/v2-storm-full.png) |

All stills use seed 28 and a 75-second rise. The [unscaled 54 s detail](Preview/v2-closeup.png) is a 1024×540 crop at (0, 272). The [flash at 44.000 s](Preview/v2-storm-flash.png) captures the first peak of a double pulse. The short storm video shows the earlier pulses at 7.000 and 28.500 s.

![Storm at 45 seconds with Start, four app icons and the clock floating above the taskbar](Preview/v2-storm-45s.png)

## Measured performance

Intel UHD Graphics 770, 1920×1080, seed 28, 75-second rise. After a warm-up at 37.5 seconds, the benchmark renders 180 consecutive 60 Hz simulation steps with one final synchronized GPU readback. These figures measure offscreen throughput. Live presentation uses vertical synchronization. PNG compression, video encoding and sound synthesis are outside the timed region.

| Report | Scene analysis | Render time | Throughput |
| --- | ---: | ---: | ---: |
| [Sample](Preview/v2-sample-benchmark.txt) | 34 ms | 0.483 s | 372.9 fps |
| [Sample UI](Preview/v2-ui-benchmark.txt) | 40 ms | 0.507 s | 355.2 fps |
| [Sample UI with storm and lightning](Preview/v2-storm-benchmark.txt) | 45 ms | 0.586 s | 307.3 fps |

At 45 seconds, normal mode had 649 active streaks and 802 spray droplets. Storm Mode had 1,021 streaks and 1,695 spray droplets. Both had the same 449.12-pixel target depth. By 75 seconds the UI scene had registered 32,242 normal ledge impacts and 65,182 storm impacts.

The storm run detected six taskbar cutouts on Sample-ui.png. The center of Start rose from y = 944.41 at 20 seconds to 748.04 at 45 seconds and 523.45 at 75 seconds. At the 44-second peak the sampled green channel increased by 27.1/255 above water and 13.3/255 below water compared with the same frame with flashes off. The first audible roll measured about 9.4 dB below the rain during its active window.

## Audio dedication

The procedural rain, splash and thunder synthesis and its generated sound are dedicated to the public domain under [CC0-1.0](https://creativecommons.org/publicdomain/zero/1.0/). No external recordings or audio assets are used.
