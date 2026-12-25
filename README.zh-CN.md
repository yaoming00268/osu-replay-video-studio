# osu!lazer Replay Video Studio

[English](README.md) | **简体中文** | [日本語](README.ja.md)

一款直接复用本地 **osu!lazer 现有引擎**（`osu.Framework` + `osu.Game` + 全 4 模式）将 **`.osr` 回放无损直转高清视频**的 Windows 桌面工具，前端采用 **Rust + 矢量绘制 GUI (`eframe`/`egui`)**。

## 核心特性

- **直接复用 osu!lazer 引擎**：直接加载本地 `OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard` 与 `SoloResultsScreenV2`，输出画面与 osu!lazer 内观看完全一致（完整支持球皮/线皮、打击特效与带皮肤 Results V2 结算画面）。
- **全 4 模式支持**：完整支持 `osu!`、`osu!taiko`、`osu!catch`、`osu!mania`（含转谱）。
- **确定性零抖动帧时钟**：替换 `FramedBeatmapClock` 内部的实时墙钟为锁定步进的 `ManualClock`（实测 `maxFrameJitter = 0.000 ms`），彻底消除背景视频解码、渲染帧率波动或休眠导致的游玩卡顿。
- **后台静默无窗渲染**：离屏隐藏渲染，全程无桌面弹窗，且渲染期间扬声器静音。
- **osu!lazer & osu!stable 双库读取**：自动读取 `osu!lazer`（`client.realm` 只读快照 + `files/`）与 `osu!stable`（`osu!.db` + `scores.db` + `Songs/` + `Skins/`），并支持直接拖拽 `.osr` / `.osk` / `.osu` / `.osz` 或文件夹。
- **本地排行榜与玩家头像**：自动读取本地 `client.realm` 与 `scores.db` 成绩填充左侧排行榜，并自动拉取及磁盘缓存真实玩家头像（`https://a.ppy.sh/{id}`）。
- **背景视频与 Storyboard 调节**：图片/视频背景暗度（`0%–100%`）、模糊度、休息段提亮、视频/SB 开关均可调。
- **osu!mania 参数调节**：下落速度（`1.0–40.0`）与方向（`Down` / `Up`）可调。
- **24-bit 无损音频与 Key 音独立混音**：离线确定性 `ManagedBass` + `BassFx` 混音（支持 DT/HT/NC 变速变调），总音量 / 音乐 / Key 音与偏移独立可调；音频质量可选 **原曲直出/无损**、**24-bit FLAC**、**24-bit PCM/ALAC**、**512k / 320k / 256k / 192k AAC**（WebM 自动适配 Opus 256k）。
- **自适应速度档位与多回放并发队列**：提供 **急速**（可选 GPU 硬件编码 `NVENC`/`QSV`/`AMF` 或 CPU 多核 + 异步管道 + 跨设备自适应多回放并发）、**均衡**、**低速**（`BelowNormal` 低优先级、限制线程、最小化占用）。支持一次拖入多个 `.osr` 批量队列导出并共享同一套参数。
- **参数自动记忆**：所有设置与队列列表自动保存至 `%APPDATA%\OsuReplayStudio\settings.json`，下次启动自动恢复。

## 运行环境

- **系统**：Windows 10/11（x64）
- **osu!lazer**：本地已安装（默认 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（或 .NET 10 SDK）
- **FFmpeg**（`ffmpeg` 与 `ffprobe` 已加入系统 `PATH`）

## 快速使用（分发包）

1. 在 [Releases](../../releases) 下载 `OsuReplayStudio-v1.0.0-win-x64.zip`。
2. 解压到任意目录。
3. 双击运行 `osu_replay_studio.exe`。
4. 拖入 `.osr` 回放（支持多选加入队列）与 `.osk` 皮肤，按需调整参数后点击导出即可。

## 从源码构建

需要 **.NET 10 SDK**、**Rust**（MSVC 工具链）及 **Visual Studio C++ 生成工具**。

```powershell
# 1. 编译 C# 渲染引擎 (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. 编译 Rust 矢量 GUI (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. 一键启动
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## 开源协议

[MIT License](LICENSE)
