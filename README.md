<div align="center">

# osu! Replay Video Studio

**English** · [简体中文](README.zh-CN.md) · [日本語](README.ja.md)

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

Render **osu! replays (`.osr`) directly into crisp, zero-jitter videos** by embedding your locally installed **osu!lazer engine** (`osu.Framework` + `osu.Game` + all 4 rulesets), paired with a modern **glassmorphic Rust vector GUI (`eframe`/`egui`)**.

[What's New in v2.1.9](#whats-new-in-v219) · [Encoding Guide](#encoding-backend--120fps-smoothness-guide) · [Core Features](#core-features) · [Quick Start](#quick-start-portable-release) · [Build from Source](#building-from-source)

</div>

---

## What's New in v2.1.9

| Area | Improvement |
| --- | --- |
| **Strict H.264 VUI CFR & HRD** | Added `force-cfr=1:nal-hrd=vbr:open-gop=0` to `libx264` (`fixed_frame_rate_flag=1`, `nal_hrd_parameters_present_flag=1`), exact `fps×1000` MP4 timescale (`1/120000` @ 120fps), and `-max_interleave_delta 0` muxing so Windows/DXVA/browser players never trigger VFR micro-stutter heuristics. |
| **Smooth 120fps VBV & Thread Cap** | Capped automatic `libx264` frame-threads to `<= 16` (`lookahead_threads <= 4`), removed Turbo's silent `medium → fast` preset downgrade (now respects UI preset), scaled `rc-lookahead` to `60` frames (`0.5s` @ 120fps), and tuned 1.5s VBV (`50M/75M` @ 1080p120) with `qcomp=0.65:ipratio=1.30:crf-max` and 1-second closed GOPs (`-g 120`, `ref=2`, `-bf 0`). |
| **True BT.709 Color Pipeline** | Added explicit `scale=out_color_matrix=bt709:out_range=tv` RGB→YUV420p conversion plus `colorprim=bt709:transfer=bt709:colormatrix=bt709` so all three VUI color tags and actual pixel math match BT.709 (`1/1/1`). |
| **Tosu Sub-Step Throttling & Render Hardening** | Throttled `TosuOverlayContainer` UI updates to once per drawn frame (skipping redundant 500Hz+ sub-step redraws) with dirty-text caching (~2.2× faster 120fps exports with all 7 widgets enabled), enabled the 16-frame async pipe in `Balanced` mode, eliminated marathon clock drift, cached storyboard videos, and synced Compare exports. |

---

## Encoding Backend & 120fps Smoothness Guide

| Backend | Encoders | 120fps Playback & File Size | GPU Contention | Best For |
| --- | --- | --- | --- | --- |
| **CPU Multi-Core** *(Default)* | `libx264` / `libx265` | Ultra-smooth CFR rate control, compact files (~70 MB for 100s @ 1080p120 CRF 18) | None (OpenGL renders on GPU while CPU encodes) | **1080p120 / 60fps daily exports**, sharing, Bilibili / YouTube uploads |
| **GPU Hardware** *(Optional)* | `h264_nvenc` / `hevc_nvenc` / `QSV` / `AMF` | Faster raw encode throughput, larger VBR files; auto-falls back to CPU if unavailable | Shares GPU with OpenGL off-screen rendering | Quick local drafts or high-resolution (`1440p` / `4K`) batch runs |

> [!TIP]
> **Recommended 120fps Preset**: `1920×1080` · `120 fps` · Speed Mode **Turbo** · Backend **CPU Multi-Core** · `libx264` · `CRF 18`. Automatically applies `force-cfr=1`, `nal-hrd=vbr`, `-bf 0`, 1s closed GOP (`-g 120`), `threads<=16`, and full `BT.709` conversion.

---

## Core Features

### 1. Direct osu!lazer Engine & Dual Client Support
- **Pixel-Accurate Gameplay Parity**: Embeds local `OsuGameBase`, `ReplayPlayer`, `SkinManager`, `BackgroundScreenBeatmap`, `Storyboard`, and `SoloResultsScreenV2` — preserving legacy orb/bar skins, hit lighting, storyboard/video backgrounds, and skinned Results V2.
- **Selectable Scoring Ruleset (`v1` / `v2` / `v3 Lazer`) & Display Mode**: Framed segmented pills for **Scoring Ruleset (`Auto` / `v1` / `v2` / `v3`)** and **Score Display Mode (`Auto` / `Standardised 1M` / `Classic`)** across **Studio**, **Queue**, and **Compare** (per-slot). Re-judges any replay under **ScoreV1 Classic (`v1`)**, **ScoreV2 (`v2`)**, or **osu!lazer (`v3`)** — including exact live-beatmap osu!mania v1 combined LN judgements (no double-counting overflow to `1,000,000`), `DT`/`HT`/custom-rate `SpeedMultiplier`-scaled hit windows, no combo break on early LN release when head was hit, MAX/yellow-300 both counting 100% accuracy, 1M Bonus ScoreV1, rank, and matching results screen. Under `v1` / `v2`, osu!lazer-style leaderboard and HUD components are suppressed (keeping `Legacy*` skin HUD intact).
- **Native osu!lazer Live PP Engine (Unmodified During Forced Scoring)**: Ports `PerformancePointsCounter` (`TimedDifficultyAttributes` + `ScoreProcessor.PopulateScore` + `PerformanceCalculator.Calculate` + `SimulateAutoplay` SS PP) across all 4 modes. Under forced scoring, `NativeUnmodifiedPpTracker` preserves original replay PP across gameplay HUD, Tosu Live PP, and `SoloResultsScreenV2`.
- **Deterministic Zero-Jitter Clock & Silent Off-Screen Rendering**: Lockstep `ManualClock` (`0.000 ms` frame jitter) with partial-bind warnings, zero popup windows, and muted live speakers.
- **24-bit Lossless Audio & Keysound Mixing**: Offline deterministic `ManagedBass` + `BassFx` mixdown supporting DT/HT/NC speed mods, independent master/music/keysound volumes, audio offset, and **Original Stream Copy / 24-bit FLAC / PCM / ALAC / AAC 320k–192k** (auto-clamped to Opus 256k for WebM).

### 2. osu!lazer-Style 3-Level Beatmap Library with Cover Art
- **Separated `osu!lazer` & `osu!stable` Libraries**: Read-only access to `osu!lazer` (`client.realm` + `files/`) and `osu!stable` (`osu!.db`, `scores.db`, `collection.db`, `Data/r/*.osr`, `Songs/`, `Skins/`) without locking your running game.
- **Aspect-Adaptive Cover Art Thumbnails**: Background decoding of extensionless `osu!lazer` hashed covers and `osu!stable` `.osu` `[Events]` backgrounds (JPG/PNG/WebP/BMP) with true `object-fit: cover` UV cropping, rounded-corner clipping, and an LRU GPU texture cache.
- **3-Level Navigation & Official Search Syntax**: Browse **BeatmapSet List → Difficulty List → Local Scores List** (plus All Scores). Supports `star>`, `ar>=`, `cs`, `od`, `hp`, `bpm`, `keys`, `length`, `status=`, `rank=`, `mod=`, `acc>=`, `pp`, `combo`, `miss`, `player=`, exclusions (`-7k`), quoted phrases, collections, sorting, single-click export, and multi-select batch queueing.
- **Parameterized Mods & Dual Native Results Styles**: Displays exact mod parameters (`DT(1.2x)`, `NC(1.35x)`, `HT(0.85x)`, `DA(AR9.5/OD9)`, `WU(1.0->1.5x)`, `RD(#1234)`) and uses authentic built-in `ArgonSkin` (`SoloResultsScreenV2` / `SoloResultsScreen`) or `LegacyRankingPanel` for osu!lazer / osu!stable results styles.

### 3. Arbitrary Video Aspect Ratios
- **Any Even Resolution (`360×360` to `3840×3840`)**: Supports `16:9`, `9:16` vertical (Shorts/TikTok/Bilibili), `4:3`, `1:1`, `21:9`, `16:10`, `3:2`, or custom `W×H`.
- **Short-Edge Quality Tiers & Windows Clamp Protection**: Pick `480p` / `720p` / `1080p` / `1440p` / `4K` along the short edge, swap `W↔H` in one click, and rely on Win32 `SWP_NOSENDCHANGING` protection so vertical videos never stretch on 1080p monitors.

### 4. Up to 8-Slot Multi-Screen Comparison
- **2–8 Completely Independent Slots**: Per-slot replay, client source, skin (`.osk` / folder / installed), corner label, scoring ruleset, background dim/blur, storyboard/video toggle, mania scroll speed & direction, HUD/results settings, audio volumes/offset, and Tosu overlay override.
- **10 Flexible Layouts**: `auto_grid`, `horizontal_strip` (`1×N`), `vertical_strip` (`N×1`), `grid_2x2`, `grid_3x2`, `grid_4x2`, `grid_2x4`, `featured_left`, `featured_top`, and `pip_bottom_right`, with adaptive concurrency and per-slot / mixed / stereo-split audio routing.

### 5. Draggable, Aspect-Adaptive Tosu Overlays
- **7 Community-Inspired Themes**: `Argon Lazer` (default), `Acrylic Pill`, `Tosu Minimal`, `Stream Dock`, `Sakura Glass`, `Neon Cyber`, and `Clean Light`.
- **7 Real-Time Telemetry Widgets**:
  - **Dan & Difficulty Badge** (SunnyXxy Star-Rating-Rebirth + `osumania_map_analyser` RC & LN Dan, 5-tier intra-dan degrees `low`..`high`, pattern clustering with BPM/share/SV/Vibro)
  - **Real-Time Live Dan Monitor** (Gaussian 90th-percentile windowed RC/LN Dan progression & live sparkline)
  - **UR & Hit Error Bar** (live UR/cvUR, signed mean offset, color-coded timing windows)
  - **Live PP & Hit Counter** (timed `DifficultyCalculator` live PP, FC PP, color-coded MAX/300/200/100/50/Miss)
  - **Strain / Density Graph** & **KPS Monitor**
  - **User-Configurable Key Overlay** (4K/7K/Std/Taiko presets, scrolling waterfall press trails, per-key counts, Live/Peak/Avg KPS)
- **Interactive Drag-and-Drop Canvas**: Ratio-matched preview with magnetic snap guides (`Shift` for free placement), L-corner drag brackets, quick visibility chip bar (`Show All` / `Hide All`), **4 built-in osu!lazer fonts** (`Torus`, `Torus Alternate`, `Inter`, `Venera`), one-click layout presets, and independent controls for overall opacity, card background opacity (`0%` transparent), global & per-widget border opacity (`0%–100%` or Follow Global), corner radius, and per-widget scale (`0.50x–2.00x`).

### 6. Modern Glassmorphic Rust Vector GUI
- **6-Page Navigation**: `Library`, `Studio`, `Compare`, `Plugins`, `Queue`, and `Settings`.
- **4 Frosted Glass Themes**: `Obsidian Glass`, `Sakura Frosted`, `Arctic Aurora`, and `Light Frosted` (WCAG AA), plus custom accent color, glass opacity, corner radius, UI scale, and responsive sidebar auto-collapse.
- **Adaptive Speed Modes & Auto-Clearing Queue**: **Turbo**, **Balanced**, and **Low** (`BelowNormal`) modes; completed batch items are automatically removed and excluded from saved state. All settings persist to `%APPDATA%\OsuReplayStudio\settings.json`.

---

## Requirements

- **OS**: Windows 10/11 (x64)
- **osu!lazer**: Installed locally (default `%LOCALAPPDATA%\osulazer\current`)
- **.NET 10 Runtime** (or .NET 10 SDK)
- **FFmpeg** (`ffmpeg` and `ffprobe` in `PATH`)
- *(Optional)* **osu!stable** installation for dual-library browsing & Classic replays

## Quick Start (Portable Release)

1. Download `OsuReplayStudio-v2.1.9-win-x64.zip` from [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases).
2. Extract the archive to any folder.
3. Run `osu_replay_studio.exe`.
4. Pick scores from the 3-level **Library** (`osu!lazer` / `osu!stable`), send to **Queue** or **Compare** (`#1–#8`), customize overlays in **Plugins**, or drag & drop `.osr` / `.osk` / `.osu` / `.osz` files directly onto the window.

## Building from Source

Requires **.NET 10 SDK**, **Rust** (stable MSVC toolchain), and **Visual Studio C++ Build Tools**.

```powershell
# 1. Build the C# osu!lazer render engine (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. Build the Rust vector GUI (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. Run unit & integration checks
cargo test --manifest-path gui\Cargo.toml
powershell -ExecutionPolicy Bypass -File tests\run_verification.ps1

# 4. Launch
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## License

[MIT License](LICENSE)
