# Colourwave

Per-display colour tuning for Windows 10 and 11, aimed at gaming. It adjusts brightness, contrast, gamma, saturation, vibrance, temperature, tint, RGB channels, shadows, highlights, levels, colour balance and tone curves. All changes are applied live to the selected monitor.

**No injection.** Colourwave never touches game processes. It uses only documented, user-mode Windows paths:

| What | How |
|---|---|
| Tone, white point, RGB, levels, balance, curves | GDI hardware gamma ramp (`SetDeviceGammaRamp`), one per display, with smooth transitions |
| Saturation / vibrance | GPU driver: NVIDIA Digital Vibrance (NVAPI) or AMD display saturation (ADL). Per display, works in exclusive fullscreen. Otherwise the Windows Magnification colour matrix |
| Hotkeys | `RegisterHotKey` (no keyboard hooks) |
| Game profiles | Polls process names (or the foreground process). Game processes are never opened |

## Features
- 11 pages: Dashboard, Displays (arrangement map, per-display enable, HDR/primary/active badges), Colour tuning, RGB editor, Curves (draggable master/R/G/B curves), Presets, Profiles, Game profiles, Hotkeys, Settings, About. Also a first-run tour, toasts, a tray menu and a hotkey on-screen display.
- 33 built-in presets: Gaming (Competitive, FPS, Visibility, Low-light visibility, High contrast, Enemy visibility, Balanced). Game profiles (Rust, CS2, Fortnite, Valorant, Call of Duty, Minecraft, GTA, Apex, Tarkov, PUBG, Overwatch 2, General). Styles (Vibrant, Ultra vibrant, Natural, Cinematic, Warm, Cool, Neutral, Soft, Deep contrast, Rich colour). Comfort (Night, Reading, Movie, Greyscale).
- Presets: preview live, apply, favourite, customise, duplicate, rename, delete, import, export.
- Profiles: unlimited, with search, categories, favourites and recents. Each can be linked to a display, a game `.exe` or a hotkey.
- Undo/redo, per-group and per-channel reset. Compare as Tuned, Original or Previous profile, plus hold-to-compare.
- Safety:
  - Original ramps (including ICC calibration) are captured to `recovery.json` and restored on exit or after a crash.
  - Emergency reset: **Ctrl+Alt+F12**.
  - The output can never be dimmed below a readable level.
  - If a game resets the ramp, Colourwave detects it and re-applies the adjustment.
  - Windows' ramp limit is handled by applying the strongest strength Windows accepts. Unlocking the full range (`GdiIcmGammaRange`) is optional and always asks you first.

## Build
Requires the .NET 8 SDK. It builds on Windows or Linux; Linux builds use `EnableWindowsTargeting`.

```
dotnet test tests/Colourwave.Core.Tests
dotnet publish src/Colourwave -c Release -o dist      # dist/Colourwave.exe, self-contained single file
ISCC installer/Colourwave.iss                         # optional installer (Inno Setup 6)
```

`Colourwave.exe --selftest <dir>` runs the real app against an isolated config folder. It opens every page, exercises the engine and the library, fails on any binding error, and writes screenshots. CI runs it on `windows-latest` (`.github/workflows/build.yml`), and the exe, installer and screenshots are uploaded as artifacts.

## Updates
- On start and every 6 hours, the app checks the latest GitHub release.
- An update is accepted only if all of these hold:
  - it is newer and not a pre-release;
  - every download URL is HTTPS on a GitHub host, including after redirects;
  - the release includes `SHA256SUMS.txt`;
  - the installer's SHA-256 matches that file.
- A verified update installs silently when Colourwave exits, or immediately with **Restart & update**. Turn off *Install updates automatically* to be asked first.
- To publish a release, push a tag (`git tag v1.1.0 && git push origin v1.1.0`). CI then tests, self-tests, builds the installer and portable exe, and writes `SHA256SUMS.txt`.

## Security
- No admin rights, no hooks, no injection.
- Native DLLs load only from System32.
- `reg.exe` and PowerShell are launched by full System32 path.
- Links open only if they are `https` or an existing folder.
- Imported profile packs are size-, count- and length-limited; hotkeys are stripped and game paths reduced to file names.

## Layout
- `src/Colourwave.Core`: pure logic, unit-tested: parameters, colour math/LUT builder, curves, presets, models, storage, undo history.
- `src/Colourwave/Native`: Win32, DisplayConfig, Magnification and NVAPI interop.
- `src/Colourwave/Services`: display detection, colour engine, hotkeys, game watcher, tray, Windows integration.
- `src/Colourwave/ViewModels`, `Views`, `Controls`, `Themes`: the WPF UI. Custom controls are the curve editor, ramp preview and hotkey box.

## Exclusive fullscreen
- **Tone adjustments:** the gamma ramp is applied by the GPU after the game's own output, so it reaches exclusive fullscreen.
  - Games often reset gamma when they start, change resolution or regain focus.
  - On every focus change, Colourwave re-applies at 0.3, 1.5, 4 and 8 seconds.
  - While a fullscreen app is in front, it also re-applies every 1.5 seconds. Detection uses `SHQueryUserNotificationState`.
- **Saturation:** the NVIDIA and AMD driver paths work in exclusive fullscreen and are re-sent after focus changes.
- **On-screen overlay:** suppressed while a fullscreen app is in front, because a topmost window can knock a game out of exclusive mode.

## Compatibility
- **Gamma ramp unavailable** (HDR on, or the driver refuses it): the linear part of the adjustment moves to the Windows colour matrix automatically.
- **Monitor moved** to another port, cable or driver: its settings are found again by monitor name.
- **Startup, resume and unlock:** colours are re-applied at 2, 6, 15 and 30 seconds, because GPU drivers that are still loading can drop the first ramp.
- **Display changes:** a plugged-in or unplugged monitor, or a resolution change, re-detects displays and re-applies.

## Limits
- With HDR on, or on a driver that refuses gamma ramps, Colourwave approximates brightness, contrast, black level, temperature, tint, RGB and saturation with the Windows colour matrix. Gamma, curves and shadow/highlight controls need a working gamma ramp. The matrix applies to all displays at once.
- On Intel and other GPUs, saturation falls back to the Windows colour matrix. It applies to all displays at once and does not reach exclusive fullscreen; use borderless there.
