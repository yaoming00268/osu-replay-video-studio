# osu! Replay Video Studio

**English** | [简体中文](README.zh-CN.md) | [日本語](README.ja.md)

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

A Windows desktop application that renders **osu! replays (`.osr`) directly into crisp, high-bitrate videos** by embedding your locally installed **osu!lazer engine** (`osu.Framework` + `osu.Game` + all 4 rulesets), paired with a modern **glassmorphic Rust vector-drawn GUI (`eframe`/`egui`)**.

## Key Features (v2.1.8)

### 1. Direct osu!lazer Engine & Dual Client Support
- **Pixel-Accurate Gameplay Parity**: Embeds local `OsuGameBase`, `ReplayPlayer`, `SkinManager`, `BackgroundScreenBeatmap`, `Storyboard`, and `SoloResultsScreenV2` — preserving legacy orb/bar skins, hit lighting, storyboard/video backgrounds, and skinned Results V2.
- **Selectable Scoring Ruleset (`v1` / `v2` / `v3 Lazer`) & Display Mode**: Prominent framed segmented pills for both **Scoring Ruleset (`Auto` / `v1` / `v2` / `v3`)** and **Score Display Mode (`Auto` / `Standardised 1M` / `Classic`)** across **Studio**, **Queue**, and **Compare** (per-slot) force any replay (regardless of which client it was set on) to re-judge and render under **ScoreV1 Classic (`v1`)**, **ScoreV2 (`v2`)**, or **osu!lazer (`v3`)** — including exact live-beatmap osu!mania v1 combined LN (long note) judgements (no double-counting overflow to `1,000,000`), `DT`/`HT`/custom-rate `SpeedMultiplier`-scaled hit windows, no combo break on early LN release when head was hit, MAX/yellow-300 both counting 100% accuracy, 1M Bonus ScoreV1, rank, and matching results screen. Under `v1` / `v2` scoring, osu!lazer-style gameplay leaderboard and HUD components are automatically suppressed (keeping authentic `Legacy*` skin HUD components and leaving `v3` / `Auto` unchanged). Switching beatmap/client source never overrides your chosen scoring version.
- **Native osu!lazer Live PP Engine (Unmodified During Forced Scoring)**: Ports `PerformancePointsCounter` (`TimedDifficultyAttributes` + `ScoreProcessor.PopulateScore` + `PerformanceCalculator.Calculate` + `SimulateAutoplay` SS PP) for exact real-time PP, accuracy, and judgement tracking across all 4 modes. When forced scoring (`v1` / `v2` / `v3`) is enabled, `NativeUnmodifiedPpTracker` tracks the replay's original mods and original hit windows independently so gameplay HUD PP, Tosu Live PP, and `SoloResultsScreenV2` PP breakdown remain completely unchanged.
- **Deterministic Zero-Jitter Clock & High-FPS Video Stability**: Replaces internal wall-clock references with a lockstep frame clock (`0.000 ms` frame jitter) with partial-bind warnings and `jitterSpikes` telemetry; enforces CFR (`-fps_mode cfr`), BT.709 color tags, capped VBR/CRF bitrate spikes (`-maxrate`/`-bufsize`), and zero B-frame reordering (`-bf 0`) at `>= 90fps` (e.g. `1080p120`) for strictly monotonic playback (`PTS == DTS`). Background video sync waits up to `500ms` (`1500ms` when buffering) with sub-frame tolerance, preview thumbnails save asynchronously across all speed modes, and Turbo mode uses a 16-frame encoder pipe buffer.
- **Explicit GPU / CPU Encoding Backend Control**: Choose **CPU Multi-Core (`libx264`/`libx265`, new default)** or **GPU Hardware (`NVENC`/`QSV`/`AMF`)** directly from both **Studio** and **Settings**, with automatic fallback notices when a hardware encoder is unavailable.
- **Silent Off-Screen Rendering**: Renders completely in the background with zero popup windows and muted live speakers.
- **24-bit Lossless Audio & Keysound Mixing**: Offline deterministic `ManagedBass` + `BassFx` mixdown supporting DT/HT/NC speed mods, independent master/music/keysound volumes, audio offset, and **Original Stream Copy / 24-bit FLAC / PCM / ALAC / AAC 320k–192k** (auto-clamped to Opus 256k for WebM).

### 2. osu!lazer-Style 3-Level Beatmap Library with Cover Art
- **Separated `osu!lazer` & `osu!stable` Libraries**: Reads both `osu!lazer` (`client.realm` read-only snapshot + `files/`) and `osu!stable` (`osu!.db`, `scores.db`, `collection.db`, `Data/r/*.osr`, `Songs/`, `Skins/`) without locking your running game.
- **Aspect-Adaptive Cover Art Thumbnails**: Background worker decodes both extensionless `osu!lazer` hashed covers and `osu!stable` `.osu` `[Events]` backgrounds (JPG/PNG/WebP/BMP) with true CSS `object-fit: cover` UV cropping, rounded-corner clipping (zero square corners poking out), and an LRU GPU texture cache.
- **3-Level Hierarchy**: Clean osu!lazer-style navigation across **BeatmapSet List (with cover art & star spectrum strip) → Difficulty List (with hero banner & stat cards) → Local Scores List** (plus an All Scores view).
- **Official osu! Search & Filter Syntax**: Supports `star>`, `ar>=`, `cs`, `od`, `hp`, `bpm`, `keys`, `length`, `status=`, `rank=`, `mod=`, `acc>=`, `pp`, `combo`, `miss`, `player=`, exclusions (`-7k`), quoted phrases, collections, sorting, single-click export, and multi-select batch queueing.
- **Parameterized Mod Display**: Shows exact mod parameters across score lists, replay summary, overlays, and results screens (e.g., `DT(1.2x)`, `NC(1.35x)`, `HT(0.85x)`, `DA(AR9.5/OD9)`, `WU(1.0->1.5x)`, `RD(#1234)`). Search supports both base acronyms (`mod=dt`) and parameterized rates (`mod=1.2x`).
- **Dual Results Screen Style**: Uses osu!lazer's authentic built-in results screens for both styles — **osu!lazer Results** switches to the built-in `ArgonSkin` (or classic `SoloResultsScreen` when V2 is off) so legacy `.osk` skins never hijack it, while **osu!stable Results** keeps your legacy `.osk` skin active (`DefaultLegacySkin` if using a modern default skin) and renders osu!lazer's native `LegacyRankingPanel`.

### 3. Arbitrary Video Aspect Ratios
- **Any Even Resolution (`360×360` to `3840×3840`)**: Not limited to `16:9` — easily render `9:16` vertical (Shorts/TikTok/Bilibili), `4:3`, `1:1` square, `21:9` ultrawide, `16:10`, `3:2`, or custom `W×H`.
- **Short-Edge Quality Tiers & Swap Controls**: Pick `480p` / `720p` / `1080p` / `1440p` / `4K` calculated along the short edge, toggle aspect lock, or swap `W↔H` in one click.
- **Windows Clamp Protection**: Built-in Win32 `SWP_NOSENDCHANGING` guard + exact-aspect fallback ensures vertical/tall outputs never stretch on smaller monitors.

### 4. Up to 8-Slot Multi-Screen Comparison
- **2–8 Completely Independent Slots**: Every slot has its own replay, client source, skin (`.osk` / folder / installed), corner label, Classic scoring toggle, background dim/blur, storyboard/video toggle, mania scroll speed & direction, HUD/results settings, audio volumes/offset, and independent Tosu overlay toggle/theme override.
- **10 Flexible Layouts**: `auto_grid`, `horizontal_strip` (`1×N`), `vertical_strip` (`N×1`), `grid_2x2`, `grid_3x2`, `grid_4x2`, `grid_2x4`, `featured_left`, `featured_top`, and `pip_bottom_right`.
- **Frame-Accurate Sync & Adaptive Parallelism**: Snaps per-slot trim offsets to exact integer frame boundaries (`trim=start_frame=...`, unified `fps`) via FFmpeg `-/filter_complex` scripts with high-FPS stability flags, scales concurrency automatically to available RAM/CPU, and offers per-slot, mixed, or stereo-split audio routing.

### 5. Draggable, Aspect-Adaptive, Community-Grade Tosu Overlays
- **7 Community-Inspired Themes**: `Argon Lazer` (default), `Acrylic Pill`, `Tosu Minimal`, `Stream Dock`, `Sakura Glass`, `Neon Cyber`, and `Clean Light`.
- **7 Real-Time Telemetry Widgets**:
  - **Dan & Difficulty Badge** (SunnyXxy Star-Rating-Rebirth + `osumania_map_analyser` RC & LN Dan, 5-tier intra-dan degrees `low`..`high`, RC/LN pattern clustering with BPM/share/SV/Vibro, parameterized mods, 4D stats, peak NPS)
  - **Real-Time Live Dan Monitor** (sliding Gaussian 90th-percentile windowed RC/LN Dan & difficulty progression with degree bar and live sparkline playhead)
  - **UR & Hit Error Bar** (live UR/cvUR, signed mean offset, color-coded pill timing windows & alpha-faded ticks)
  - **Live PP & Hit Counter** (timed `DifficultyCalculator` live PP, FC PP, color-coded MAX/300/200/100/50/Miss buckets)
  - **Strain / Density Graph** (bright played bars vs dimmed unplayed bars with playhead)
  - **KPS Monitor** (tabular live KPS, peak KPS, total hits, live activity bar)
  - **User-Configurable Key Overlay** (custom key labels & presets for 4K/7K/Std/Taiko, scrolling waterfall press trails, per-key hit counts, and Live/Peak/Avg KPS + total presses)
- **Interactive Drag-and-Drop Canvas**: Drag widgets directly on a ratio-matched preview canvas (with magnetic snap guides; hold `Shift` for free placement; L-corner drag brackets instead of solid selection boxes so deselected or `0%`-border widgets never show stray rectangles), toggle any individual widget via the quick visibility chip bar (`Show All` / `Hide All`), pick from **4 built-in osu!lazer font families** (`Torus`, `Torus Alternate`, `Inter`, `Venera`), apply one-click layout presets (`Balanced`, `9:16 Vertical`, `Mania Symmetric`, `Bottom Dock`), and tune **overall opacity, card background opacity (`0%` transparent), global and per-widget independent border opacity (`0%–100%` or Follow Global — native alpha-independent rounded borders even at `0%` card background, plus crisp 4-edge `0px` square borders), corner radius, global scale, per-widget scale (`0.50x–2.00x`), and per-widget opacity**. Normalized viewport coordinates keep layouts intact across any aspect ratio.

### 6. Modern Glassmorphic Rust Vector GUI
- **6-Page Navigation**: `Library`, `Studio`, `Compare`, `Plugins`, `Queue`, and `Settings`.
- **4 Frosted Glass Themes**: `Obsidian Glass`, `Sakura Frosted`, `Arctic Aurora`, and `Light Frosted` (WCAG AA badges), plus custom accent color, glass opacity, corner radius, UI scale, unclipped `ScrollArea`-safe vector progress bars and preview frames, and responsive sidebar auto-collapse on narrow windows.
- **Adaptive Speed Modes, Auto-Clearing Queue & Persistence**: Choose **Turbo** (GPU `NVENC`/`QSV`/`AMF` or CPU multi-core + hardware-adaptive concurrent batching), **Balanced**, or **Low** (`BelowNormal`, minimal footprint). Completed batch queue items are automatically removed (keeping active worker indices synchronized) and excluded from saved state. All settings persist automatically to `%APPDATA%\OsuReplayStudio\settings.json`.

## Requirements

- **OS**: Windows 10/11 (x64)
- **osu!lazer**: Installed locally (default `%LOCALAPPDATA%\osulazer\current`)
- **.NET 10 Runtime** (or .NET 10 SDK)
- **FFmpeg** (`ffmpeg` and `ffprobe` in `PATH`)
- *(Optional)* **osu!stable** installation for dual-library browsing & Classic replays

## Quick Start (Portable Release)

1. Download `OsuReplayStudio-v2.1.8-win-x64.zip` from [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases).
2. Extract the archive to any folder.
3. Run `osu_replay_studio.exe`.
4. **Browse & Export**: Pick scores directly from the 3-level **Library** (`osu!lazer` / `osu!stable`), send scores to the **Queue** or **Compare** slots (`#1–#8`), customize overlays in **Plugins**, or drag & drop `.osr` / `.osk` / `.osu` / `.osz` files straight onto the window.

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
