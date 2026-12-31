# Rainy Desktop

A Windows x64 Direct3D 11 screensaver. Rain falls across a single snapshot, beads on window frames and drips down their borders. A refracting pool rises to 69% of the screen over 75 seconds. Rain, waves and sound continue at the final level until you exit.

[Watch the 76-second preview with sound](Preview/v1-rain.mp4) · [View the unscaled detail](Preview/v1-closeup.png)

![Rain splashing against toolbar buttons and the waterline at 54 seconds](Preview/v1-closeup.png)

## Try it

Run a silent windowed preview on the synthetic desktop from the project directory.

```powershell
.\Test-Windowed.bat --image Sample-ui.png --seed 28 --mute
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

The test script uses both supplied 1920×1080 samples. It checks binary equality, image contrast and crest position, rising water, active spray, crowns, ledge hits and trickles. It compares direct, sequential and backward seeks, compares raw BGRA pixels with PNG readback and measures stereo separation and the rain envelope. It rewrites the gallery and benchmark reports in `Preview`.

Only `-Video` needs FFmpeg. It searches PATH and the WinGet Gyan.FFmpeg package directory. It pipes 2,280 raw frames to libx264 and pairs them with an independently synthesized WAV using the same image, seed, duration and clock. The supplied MP4 is 19,044,676 bytes, 1280×720 at 30 fps, H.264 yuv420p with stereo AAC at 48 kHz.

## Controls and command line

The EXE and SCR accept the same switches. Run without arguments to open settings. **Save** writes the duration in seconds and mute state on separate lines to `%LOCALAPPDATA%\RainyDesktop\settings.txt`. Defaults are 75 seconds and sound on. Command-line overrides last for one run.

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
| `--screenshot-at S FILE.png` | Render a timestamp in seconds. Repeat in any order. |
| `--benchmark FILE.txt` | Time 180 offscreen frames and include counters for requested screenshots. |
| `--export-audio S FILE.wav` | Write S seconds of 48 kHz stereo 16-bit PCM. |
| `--frames FPS S` | Write raw BGRA frames to binary stdout at 1–120 fps for S seconds. Width is 1280 with aspect-preserving even height. |

Screenshots use source dimensions unless combined with `--frames`, in which case they use the stream dimensions. For binary output on Windows PowerShell, use the process stream as shown in `Test-Render.ps1`. Text pipelines can corrupt raw frames.

```powershell
.\RainyDesktop.exe --image Sample-ui.png --seed 28 --screenshot-at 45 rain.png --benchmark timing.txt
.\RainyDesktop.exe --seed 28 --image Sample-ui.png --export-audio 76 rain.wav
```

## Simulation and rendering

- **Contours.cs** takes the strongest color-channel Sobel gradient and tracks long, nearly axis-aligned ridges. It filters short text strokes and keeps lower-contrast shelves. Detection works from pixels alone, so wallpaper features can also catch rain.
- **Simulation.cs** sweeps layered streaks along a seeded wind direction at 60 Hz. Ledge collisions throw smaller droplets under gravity and leave a wet film. Clinging beads can run along nearby vertical edges. Water impacts excite a 640-node damped wave, short-lived foam, crowns and returning spray.
- **Renderer.cs** binds D3D11 and DXGI directly. **Rain.hlsl** refracts the submerged snapshot using moving normals and local wave slope, then adds depth absorption, caustics, inverted reflections, a bright meniscus and foam. It draws the droplets as oriented quads.
- **Sound.cs** filters independent and shared noise for stereo rainfall. Selected impacts excite panned ticks, rising bubble tones and splash tails. Water sounds gain strength as the level rises. Live playback uses waveOut and continues silently if no device opens.

The simulation advances to whole physics ticks. A backward seek resets the seed and replays the same steps. Rendering never advances the random stream. Pixel comparisons are intended for the same image, settings, output dimensions and GPU environment. Different drivers may round shader results differently.

## Preview gallery

| Synthetic desktop | 5 s | 20 s | 45 s | 75 s |
| --- | --- | --- | --- | --- |
| Sample | [![5 s](Preview/v1-sample-05s.png)](Preview/v1-sample-05s.png) | [![20 s](Preview/v1-sample-20s.png)](Preview/v1-sample-20s.png) | [![45 s](Preview/v1-sample-45s.png)](Preview/v1-sample-45s.png) | [![75 s](Preview/v1-sample-full.png)](Preview/v1-sample-full.png) |
| Sample UI | [![5 s](Preview/v1-ui-05s.png)](Preview/v1-ui-05s.png) | [![20 s](Preview/v1-ui-20s.png)](Preview/v1-ui-20s.png) | [![45 s](Preview/v1-ui-45s.png)](Preview/v1-ui-45s.png) | [![75 s](Preview/v1-ui-full.png)](Preview/v1-ui-full.png) |

## Measured performance

Intel UHD Graphics 770, 1920×1080, seed 28, 75-second rise. After a warm-up at 37.5 seconds, the benchmark renders 180 consecutive 60 Hz simulation steps with one final synchronized GPU readback. These figures measure offscreen throughput. Live presentation uses vertical synchronization. PNG compression, video encoding and sound synthesis are outside the timed region.

| Report | Scene analysis | Render time | Throughput |
| --- | ---: | ---: | ---: |
| [Sample](Preview/v1-sample-benchmark.txt) | 28 ms | 0.455 s | 395.8 fps |
| [Sample UI](Preview/v1-ui-benchmark.txt) | 33 ms | 0.464 s | 388.1 fps |

Mean target depths at the four timestamps were 54.35, 202.39, 449.12 and 745.20 pixels. The UI run registered 32,242 ledge impacts and 1,369 border trickles by 75 seconds. Five-second stereo RMS windows starting at 0, 35 and 71 seconds measured −29.8, −26.3 and −23.3 dBFS.

## Audio dedication

The procedural rain synthesis and its generated sound are dedicated to the public domain under [CC0-1.0](https://creativecommons.org/publicdomain/zero/1.0/). No external recordings or audio assets are used.
