# osu!lazer Replay Video Studio

**English** | [简体中文](README.zh-CN.md) | [日本語](README.ja.md)

A Windows desktop tool that renders **osu! replays (`.osr`) directly into high-quality videos** by embedding your locally installed **osu!lazer engine** (`osu.Framework` + `osu.Game` + all 4 rulesets), paired with a modern **Rust vector-drawn GUI (`eframe`/`egui`)**.

## Features

- **Direct osu!lazer Engine** — Reuses your local `OsuGameBase`, `ReplayPlayer`, `SkinManager`, `BackgroundScreenBeatmap`, `Storyboard`, and `SoloResultsScreenV2` directly. Output matches in-game playback pixel-for-pixel (including legacy orb/bar skins, hit lighting, and skinned Results V2).
- **All 4 Game Modes** — Full support for `osu!`, `osu!taiko`, `osu!catch`, and `osu!mania` (including beatmap converts).
- **Deterministic Zero-Jitter Clock** — Replaces osu!lazer's internal wall-clock references with a lockstep frame clock (`0.000 ms` frame jitter), eliminating stuttering regardless of background video decoding, render speed, or frame sleeps.
- **Background Silent Rendering** — Renders silently off-screen with zero popup windows and muted live speakers.
- **Dual Library Support** — Reads beatmaps, skins, and local scores from **osu!lazer** (`client.realm` read-only snapshot + `files/`) and **osu!stable** (`osu!.db` + `scores.db` + `Songs/` + `Skins/`), plus drag-and-drop `.osr` / `.osk` / `.osu` / `.osz` / folders.
- **Local Leaderboard & Player Avatars** — Loads local scores from `client.realm` and `scores.db` into the in-game left-side leaderboard and automatically fetches & disk-caches real player avatars (`https://a.ppy.sh/{id}`).
- **Background Video & Storyboard Control** — Adjustable background dim (`0%–100%`) and blur for both static images and background videos, break lightening, and storyboard/video toggle.
- **osu!mania Customization** — Adjustable scroll speed (`1.0–40.0`) and scroll direction (`Down` / `Up`).
- **24-bit Lossless Audio & Keysound Mixing** — Offline deterministic `ManagedBass` + `BassFx` mixdown supporting DT/HT/NC speed mods, independent master/music/keysound volumes, audio offset, and **Original Stream Copy / 24-bit Lossless FLAC / PCM / ALAC / 512k–192k AAC** (auto-clamped to Opus 256k for WebM).
- **Adaptive Speed Modes & Concurrent Batch Queue** — Choose **Turbo** (GPU `NVENC`/`QSV`/`AMF` or CPU multi-core + async pipe + hardware-adaptive multi-replay concurrency for any PC), **Balanced**, or **Low** (`BelowNormal`, limited threads, minimal resource usage). Drag in multiple `.osr` files to queue and export with shared settings.
- **Settings Persistence** — Automatically remembers all your settings and queue items across restarts (`%APPDATA%\OsuReplayStudio\settings.json`).

## Requirements

- **OS**: Windows 10/11 (x64)
- **osu!lazer**: Installed locally (default `%LOCALAPPDATA%\osulazer\current`)
- **.NET 10 Runtime** (or .NET 10 SDK)
- **FFmpeg** (`ffmpeg` and `ffprobe` available in `PATH`)

## Quick Start (Release Package)

1. Download `OsuReplayStudio-v1.0.0-win-x64.zip` from [Releases](../../releases).
2. Extract the archive to any folder.
3. Run `osu_replay_studio.exe`.
4. Drag & drop `.osr` replay(s) and an optional `.osk` skin into the window, adjust parameters, and click **Export**!

## Building from Source

Requires **.NET 10 SDK**, **Rust** (stable MSVC toolchain), and **Visual Studio C++ Build Tools**.

```powershell
# 1. Build the C# osu!lazer render engine (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. Build the Rust vector GUI (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. Launch (or run launch.ps1)
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## License

[MIT License](LICENSE)
