<p align="center"><img src="docs/logo.png" alt="NudgeTune" width="420"></p>

# NudgeTune

Play audio and video files with a **fine pitch correction (0.1 cent steps)**, in real time.

You play along with a recording, but the piano on it is tuned to A4 = 442 Hz and yours to 440 Hz? Set a single **correction** in cents (positive = higher) and NudgeTune shifts the recording by that amount; "Auto-detect" estimates it from the recording and you fine-tune it from there. Presets cover 415, 430 and 392 Hz repertoires. By default it uses **varispeed** (like a slightly faster or slower tape): no processing artifacts, and the tempo changes by less than 0.5 %. An optional **Rubber Band** mode changes speed without changing pitch, e.g. to practise a fast passage.

Also: playlist, A–B loop, automatic estimate of the recording's pitch, export of the corrected file, per-file memory of the pitch you set. The interface is in English or Italian, following your system language.

## Install

NudgeTune needs two helpers next to it (or on your `PATH`): **libmpv** for playback and **ffmpeg** (only for export).

### Linux

```bash
sudo apt install libmpv2 ffmpeg      # Debian/Ubuntu; other distros: package "mpv-libs"/"libmpv" + "ffmpeg"
./NudgeTune                          # from the unpacked release folder
```

### Windows

1. Unpack the release zip anywhere.
2. Download a libmpv build (for example the `mpv-dev-x86_64` archive from <https://github.com/shinchiro/mpv-winbuild-cmake/releases>), and copy `libmpv-2.dll` next to `NudgeTune.exe`, renamed **`mpv-2.dll`**. The build must include Rubber Band for the "free speed" mode.
3. Download ffmpeg (<https://www.gyan.dev/ffmpeg/builds/>) and copy `ffmpeg.exe` next to `NudgeTune.exe`.
4. Run `NudgeTune.exe`.

## Use

Drag files or folders onto the window. Set the **correction** (cents, + = higher): ↑/↓ ±1 cent, Shift+↑/↓ ±0.1 cent, Ctrl+↑/↓ ±1 semitone. The buttons under the field do the same by mouse: ±1 Hz (coarse, ≈3.9 cents at A = 440) and ±1 cent (fine), repeating while held. "My A4" is only used by auto-detect and the presets. The playlist on the right can be resized. For a historical pitch (e.g. A = 420) type it in "File's A (Hz)" and press Set; "Correction to all" copies the current correction to every track. "Save…" writes a standard `.m3u` that also stores each track's correction, mode and speed (as `#NUDGETUNE:` comment lines other players ignore); "Load…" restores them, so a saved concert opens ready to play. `Space` play/pause, `←`/`→` ±5 s, `Backspace` original pitch, `A`/`B`/`L` loop. Language: `NUDGETUNE_LANG=en` or `it`.

## Build from source

```bash
dotnet build            # .NET 8 SDK
dotnet test             # needs mpv and ffmpeg installed
dotnet publish src/NudgeTune.App -c Release -r linux-x64 --self-contained   # or win-x64
```

## License

[AGPL-3.0-or-later](LICENSE). Third-party components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
