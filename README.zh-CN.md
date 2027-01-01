<div align="center">

# osu! Replay Video Studio

[English](README.md) · **简体中文** · [日本語](README.ja.md)

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

直接内嵌本地 **osu!lazer 引擎**（`osu.Framework` + `osu.Game` + 全 4 模式），将 **osu! 回放（`.osr`）离线渲染为高帧率、零抖动高清视频** 的 Windows 桌面工具，搭配 **毛玻璃质感 Rust 矢量 GUI（`eframe`/`egui`）**。

[v2.1.9 更新亮点](#v219-更新亮点) · [编码后端与 120fps 指南](#编码后端与-120fps-流畅渲染指南) · [核心特性](#核心特性) · [快速使用](#快速使用便携分发包) · [从源码构建](#从源码构建)

</div>

---

## v2.1.9 更新亮点

| 模块 | 更新内容 |
| --- | --- |
| **彻底修复 120fps 播放偶发卡顿** | 为 `libx264` 显式写入 `force-cfr=1:nal-hrd=vbr:open-gop=0`（使 H.264 VUI 的 `fixed_frame_rate_flag=1`、`nal_hrd_parameters_present_flag=1`），统一 MP4 时间基为 `fps×1000`（120fps 下 `1/120000`）并启用 `-max_interleave_delta 0` 紧密音画交错，避免 Windows/DXVA/浏览器播放器误判为 VFR 导致微卡顿与掉帧。 |
| **x264 线程上限与防码率突降 VBV** | 自动模式将 `libx264` 帧线程上限钳制在 `<= 16`（`lookahead_threads <= 4`），移除极速模式对 `medium → fast` 的静默预设降级（严格遵循界面设定），120fps 下将 `rc-lookahead` 扩至 `60` 帧（`0.5s`），采用 1.5 秒弹性 VBV（1080p120 下 `50M/75M`）配合 `qcomp=0.65:ipratio=1.30:crf-max` 与 1 秒闭 GOP（`-g 120`、`ref=2`、`-bf 0`）。 |
| **真 BT.709 色彩转换与标签对齐** | 视频编码链路显式启用 `scale=out_color_matrix=bt709:out_range=tv` 并同步写入 `colorprim/transfer/colormatrix=bt709`，确保实际 RGB→YUV 矩阵与 SPS 三项色彩标签全部严格一致（`1/1/1`）。 |
| **Tosu 子步进节流与渲染热路径加固** | `TosuOverlayContainer` 仅在即将绘制的末次子步进刷新 UI 并缓存未变化文本（全 7 组件 120fps 导出提速超 2.2 倍）；`均衡` 档位同步启用 16 帧异步管道；消除长图时钟累积漂移、缓存故事板背景视频节点，并同步至多路同屏对比导出。 |

---

## 编码后端与 120fps 流畅渲染指南

| 编码后端 | 实际编码器 | 120fps 观感与文件体积 | GPU 资源占用 | 适用场景 |
| --- | --- | --- | --- | --- |
| **CPU 多核编码** *（默认推荐）* | `libx264` / `libx265` | 码率曲线极平稳、零重排抖动，体积小（100 秒 1080p120 CRF 18 约 70 MB） | 无争抢（GPU 专心跑 OpenGL 渲染，CPU 负责编码） | **1080p120 / 60fps 日常成品导出**、B 站 / YouTube 投稿 |
| **GPU 硬件编码** *（可选）* | `h264_nvenc` / `hevc_nvenc` / `QSV` / `AMF` | 原始编码吞吐更快，VBR 体积偏大；硬件不可用时自动回退 CPU | 与 OpenGL 离屏渲染共用同一张显卡 | 本地快速预览、或 `1440p` / `4K` 大批量压制 |

> [!TIP]
> **120fps 推荐配置**：`1920×1080` · `120 fps` · 速度档位 **急速（Turbo）** · 编码后端 **CPU 多核编码** · `libx264` · `CRF 18`。程序会自动附加 `force-cfr=1`、`nal-hrd=vbr`、`-bf 0`、1 秒闭 GOP（`-g 120`）、`threads<=16` 与完整 `BT.709` 转换。

---

## 核心特性

### 1. 直接复用 osu!lazer 渲染核 & 双端兼容
- **像素级一致还原**：直接调用本地 `OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard` 与 `SoloResultsScreenV2`，完整还原球皮/条皮、击打光效、背景视频/故事板与带皮肤的结算画面（Results V2）。
- **可选 `v1` / `v2` / `v3 (lazer)` 计分规则与显示制式**：在 **快速渲染室**、**批量队列** 与 **同屏对比（每槽位独立）** 提供带外框的分段胶囊选择器，独立切换 **计分规则（`跟随回放` / `v1` / `v2` / `v3`）** 与 **计分显示（`跟随规则` / `标准化 100万` / `经典 Classic`）**。无论原回放在哪个客户端打出，都可按 **ScoreV1 经典 (`v1`)**、**ScoreV2 (`v2`)** 或 **osu!lazer (`v3`)** 重算判定、断连（cb）、实判谱面绑定的面条（LN）合并判定（修复双重计入溢出至 `1,000,000` 问题）、`DT`/`HT`/自定义倍速 `SpeedMultiplier` 缩放判定窗口、黄彩（MAX/300 同权 100% Acc）、分数、评级与结算界面；`v1` / `v2` 模式下自动隐藏 `osu!lazer` 样式排行榜与 HUD 组件（保留经典 `Legacy*` 皮肤 HUD）。
- **原生实时 PP 引擎（强改计分不改 PP）**：完整移植 `PerformancePointsCounter`（`TimedDifficultyAttributes` + `ScoreProcessor.PopulateScore` + `PerformanceCalculator.Calculate` + `SimulateAutoplay` SS PP），全 4 模式实时 PP 与游戏内原生 HUD 严格一致；启用强改计分时，`NativeUnmodifiedPpTracker` 独立锁定 HUD PP、Tosu 实时 PP 与 `SoloResultsScreenV2` 结算 PP 不受计分规则改动影响。
- **确定性零抖动时钟 & 后台静默渲染**：锁定内部时钟至逐帧 `ManualClock`（`0.000 ms` 帧抖动），全程无弹窗、不抢焦点、扬声器静音输出。
- **24-bit 无损音频与 Key 音混音**：基于 `ManagedBass` + `BassFx` 的离线确定性混音，支持 DT/HT/NC 变速、总音量/音乐/打击音独立调节与偏移校准，提供 **原音频无损直出 / 24-bit FLAC / PCM / ALAC / AAC 320k–192k**（WebM 自动适配 Opus 256k）。

### 2. 类 osu!lazer 三级谱面库 & 异步曲绘封面
- **`osu!lazer` 与 `osu!stable` 独立分库**：只读读取 `osu!lazer`（`client.realm` + `files/`）与 `osu!stable`（`osu!.db`、`scores.db`、`collection.db`、`Data/r/*.osr`、`Songs/`、`Skins/`），不锁游戏数据库，可边玩边读。
- **自适应等比曲绘封面**：后台解码无扩展名 `osu!lazer` 哈希曲绘与 `osu!stable` `.osu` `[Events]` 封面（JPG/PNG/WebP/BMP），`object-fit: cover` 居中裁切与圆角裁剪（零拉伸、无方角溢出），内置 LRU 显存纹理缓存。
- **三级层级浏览 & 官方搜索语法**：**谱面列表 → 难度列表 → 本地成绩列表**（兼有「全部本地成绩」视图），支持 `star>`、`ar>=`、`cs`、`od`、`hp`、`bpm`、`keys`、`length`、`status=`、`rank=`、`mod=`、`acc>=`、`pp`、`combo`、`miss`、`player=`、`-7k` 排除、引号短语、收藏夹、排序与多选批量入队。
- **参数化模组显示 & 双版本原生结算**：完整展示 `DT(1.2x)`、`NC(1.35x)`、`HT(0.85x)`、`DA(AR9.5/OD9)`、`WU(1.0->1.5x)`、`RD(#1234)` 等模组参数；结算支持官方 `ArgonSkin`（osu!lazer 风格）与 `LegacyRankingPanel`（osu!stable 风格），并自动缓存本地排行榜与玩家头像（`https://a.ppy.sh/{id}`）。

### 3. 任意视频比例自由调节
- **任意偶数分辨率（`360×360` ~ `3840×3840`）**：支持 `16:9`、`9:16` 竖屏（B站/抖音/Shorts）、`4:3`、`1:1`、`21:9`、`16:10`、`3:2` 及自定义宽高。
- **短边清晰度档位 & 防拉伸护栏**：按短边换算 `480p` / `720p` / `1080p` / `1440p` / `4K`，一键交换宽高，内置 Win32 `SWP_NOSENDCHANGING` 保护，1080p 屏幕导出竖屏绝不拉伸变形。

### 4. 最高 8 路同屏对比（每路参数完全独立）
- **2–8 槽位完全独立配置**：每槽位单独设置回放、客户端源、皮肤、角标、计分规则、背景暗度/模糊、故事板/视频、Mania 下落速度与方向、HUD/结算、音量/偏移及独立 Tosu 主题。
- **10 种排版布局**：自适应网格、`1×N`、`N×1`、`2×2` / `3×2` / `4×2` / `2×4`、左侧主画面、顶部主画面与右下角画中画，支持自适应并发与单路/混合/双声道分离音频。

### 5. 社区审美类 Tosu 插件（自由拖拽 + 比例自适应 + 透明度精调）
- **7 套社区风格主题**：`Argon Lazer`（默认）、`Acrylic Pill`、`Tosu Minimal`、`Stream Dock`、`Sakura Glass`、`Neon Cyber`、`Clean Light`。
- **7 大实时数据组件**：
  - **谱面段位与难度面板**（SunnyXxy Star-Rating-Rebirth + `osumania_map_analyser` RC/LN 段位、5 档程度 `low`~`high`、键型聚类/BPM/占比/SV/Vibro）
  - **实时段位监控（Live Dan）**（滑动高斯加权 90 分位 RC/LN 段位走势与播放指针）
  - **UR 与击打误差条**（实时 UR/cvUR、带正负号平均偏差与分色窗口）
  - **实时 PP 与分色判定计数**（实时 PP / FC PP 与 MAX/300/200/100/50/Miss 统计）
  - **难度密度曲线（Strain Graph）** 与 **实时按键速率（KPS Monitor）**
  - **自定义键位与 KPS 显示（Key Overlay）**（4K/7K/Std/Taiko 预设、滚动按键轨迹、单键计数、Live/Peak/Avg KPS）
- **交互式拖拽画布**：等比画布磁吸对齐（`Shift` 自由微调）、四角 L 形选中角标、7 组件快捷显隐开关条（`全显 / 全隐`）、**4 套 osu!lazer 内置字体**（`Torus`、`Torus Alternate`、`Inter`、`Venera`）、布局预设，以及整体/背景（可至 0%）/全局与单组件独立边框透明度/圆角/独立缩放（`0.50x–2.00x`）精调。

### 6. 现代化毛玻璃 Rust 矢量 GUI
- **6 大导航页面**：`谱面与成绩库`、`快速渲染室`、`同屏对比`、`Tosu 插件`、`批量队列`、`外观与设置`。
- **4 套毛玻璃主题**：`曜石琉璃`、`樱雾冰晶`、`极光冰蓝`、`晴空毛玻璃`（WCAG AA），支持自定义强调色、玻璃透明度、圆角、UI 缩放与窄窗口自动折叠侧边栏。
- **自适应性能档位 & 自动清理队列**：支持 **急速（Turbo）**、**均衡**、**低占用（BelowNormal）**；批量队列完成后自动移出并同步并发索引，所有设置自动保存至 `%APPDATA%\OsuReplayStudio\settings.json`。

---

## 运行环境

- **操作系统**：Windows 10/11（x64）
- **osu!lazer**：本地已安装（默认 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（或 .NET 10 SDK）
- **FFmpeg**（确保 `ffmpeg` 与 `ffprobe` 已加入 `PATH`）
- *（可选）* 本地安装 **osu!stable** 以启用双端谱面库与 Classic 回放浏览

## 快速使用（便携分发包）

1. 在 [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases) 下载 `OsuReplayStudio-v2.1.9-win-x64.zip`。
2. 解压到任意文件夹。
3. 双击运行 `osu_replay_studio.exe`。
4. 在 **谱面与成绩库** 按三级层级浏览曲绘与成绩，一键导出、加入 **批量队列** 或发送至 **同屏对比（1–8 号槽位）**，也可直接拖入 `.osr` / `.osk` / `.osu` / `.osz` 文件。

## 从源码构建

需要 **.NET 10 SDK**、**Rust**（stable MSVC 工具链）及 **Visual Studio C++ 生成工具**。

```powershell
# 1. 编译 C# osu!lazer 渲染引擎 (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. 编译 Rust 矢量 GUI (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. 运行单元测试与端到端校验
cargo test --manifest-path gui\Cargo.toml
powershell -ExecutionPolicy Bypass -File tests\run_verification.ps1

# 4. 一键启动
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## 开源协议

[MIT License](LICENSE)
