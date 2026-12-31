# osu! Replay Video Studio

[English](README.md) | **简体中文** | [日本語](README.ja.md)

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

一款直接内嵌本地 **osu!lazer 引擎**（`osu.Framework` + `osu.Game` + 全 4 模式）并将 **osu! 回放（`.osr`）渲染为高清视频** 的 Windows 桌面工具，搭配全新设计的 **毛玻璃质感 Rust 矢量 GUI（`eframe`/`egui`）**。

## 核心特性（v2.1.8）

### 1. 直接复用 osu!lazer 渲染核 & 双端兼容
- **像素级一致还原**：直接调用本地 `OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard` 与 `SoloResultsScreenV2`，完整还原球皮/条皮、击打光效、背景视频/故事板与带皮肤的结算画面（Results V2）。
- **可选 `v1` / `v2` / `v3 (lazer)` 计分规则与显示制式**：在 **快速渲染室**、**批量队列** 与 **同屏对比（每槽位独立）** 提供带外框的分段胶囊选择器，可独立切换 **计分规则（`跟随回放` / `v1` / `v2` / `v3`）** 与 **计分显示（`跟随规则` / `标准化 100万` / `经典 Classic`）**。无论原回放在哪个客户端打出，都可强制按 **ScoreV1 经典 (`v1`)**、**ScoreV2 (`v2`)** 或 **osu!lazer (`v3`)** 重算判定、断连（cb）、实判谱面精确绑定的面条（LN）合并判定（修复双重计入溢出至 `1,000,000` 问题）、`DT`/`HT`/自定义倍速 `SpeedMultiplier` 缩放判定窗口、黄彩（MAX/300 同权 100% Acc）、分数、评级与结算界面；`v1` / `v2` 模式下自动隐藏 `osu!lazer` 样式的排行榜与 HUD 组件（仅保留经典 `Legacy*` 皮肤 HUD，`v3` / `跟随回放` 保持不变）；切换客户端源或队列调度不再覆盖用户选定的计分规则。
- **直接复用 osu!lazer 原生实时 PP 引擎（强改计分不改 PP）**：完整移植 `PerformancePointsCounter`（`TimedDifficultyAttributes` + `ScoreProcessor.PopulateScore` + `PerformanceCalculator.Calculate` + `SimulateAutoplay` SS PP），全 4 模式实时 PP 与判定统计与游戏内原生 HUD 严格一致。启用强改计分（`v1` / `v2` / `v3`）时，`NativeUnmodifiedPpTracker` 按原回放 Mod 与原判定窗口独立追踪 PP，锁定游戏内 HUD PP、Tosu 实时 PP 与 `SoloResultsScreenV2` 结算面板 PP 不被计分规则改动影响。
- **确定性零抖动时钟 & 高帧率稳定性加固**：锁定内部实时钟至逐帧 `ManualClock`（`0.000 ms` 帧抖动），内置时钟字段部分绑定告警与 `jitterSpikes` 诊断统计；强制恒定帧率（`-fps_mode cfr`）、`BT.709` 色彩标记、按分辨率与帧率自适应码率尖峰封顶（`-maxrate`/`-bufsize`），并在 `>= 90fps`（如 `1080p120`）下自动禁用 B 帧重排（`-bf 0`）保证严格单调解码顺序（`PTS == DTS`）。背景视频同步等待提升至 `500ms`（缓冲中 `1500ms`）并支持亚帧容差；全速度档位改为异步保存实时预览图；急速模式帧管道队列扩容至 `16` 帧平滑 120fps 读写突发。
- **显式 GPU / CPU 编码后端切换**：在 **快速渲染室** 与 **外观与设置** 中可直接切换 **CPU 多核编码（`libx264`/`libx265`，新版默认）** 与 **GPU 硬件编码（`NVENC`/`QSV`/`AMF`）**，硬件不可用时自动回退并给出明确提示。
- **后台静默渲染**：全程无弹窗、不抢焦点、扬声器静音输出。
- **24-bit 无损音频与 Key 音混音**：基于 `ManagedBass` + `BassFx` 的离线确定性混音，支持 DT/HT/NC 变速、总音量/音乐/打击音独立调节与偏移校准，提供 **原音频无损直出 / 24-bit FLAC / PCM / ALAC / AAC 320k–192k**（WebM 自动适配 Opus 256k）。

### 2. 类 osu!lazer 三级谱面库 & 异步曲绘封面
- **`osu!lazer` 与 `osu!stable` 独立分库**：只读读取 `osu!lazer`（`client.realm` + `files/`）与 `osu!stable`（`osu!.db`、`scores.db`、`collection.db`、`Data/r/*.osr`、`Songs/`、`Skins/`），不锁游戏数据库，可边玩边读。
- **自适应等比曲绘封面**：后台线程解码无扩展名 `osu!lazer` 哈希曲绘与 `osu!stable` `.osu` `[Events]` 封面（JPG/PNG/WebP/BMP），采用标准 `object-fit: cover` UV 居中裁切与圆角裁剪（零拉伸压缩、无方角溢出），内置 LRU 显存纹理缓存，流畅浏览上万张谱面。
- **三级层级浏览**：仿 osu!lazer 的 **谱面列表（曲绘封面卡片 + 星级谱条）→ 该谱面难度列表（封面头图 + 难度详情卡）→ 该难度本地成绩列表**（同时保留「全部本地成绩」视图）。
- **官方搜索与筛选语法**：完整支持 `star>`、`ar>=`、`cs`、`od`、`hp`、`bpm`、`keys`、`length`、`status=`、`rank=`、`mod=`、`acc>=`、`pp`、`combo`、`miss`、`player=`、减号排除（`-7k`）、引号短语、收藏夹筛选、多字段排序，支持单键导出及跨库多选批量入队。
- **参数化模组显示**：在成绩列表、回放摘要、实时插件与结算界面完整展示模组自定义参数（如 `DT(1.2x)`、`NC(1.35x)`、`HT(0.85x)`、`DA(AR9.5/OD9)`、`WU(1.0->1.5x)`、`RD(#1234)`），搜索同时支持缩写（`mod=dt`）与参数值（`mod=1.2x`）。
- **双版本原生结算界面风格**：均直接复用 osu!lazer 官方结算组件——选择 **osu!lazer 结算** 时自动切换至内置 `ArgonSkin` 渲染纯正 Argon Results V2（关闭 V2 时渲染 `SoloResultsScreen`），避免被 `.osk` 旧皮劫持；选择 **osu!stable 结算** 时保留用户 `.osk` 旧皮（默认皮回退至 `DefaultLegacySkin`）并推送原生 `SoloResultsScreenV2`，直接使用官方内置的 `LegacyRankingPanel`。
- **本地排行榜与真实玩家头像**：读取本地成绩生成左侧游玩排行榜，自动抓取并本地缓存玩家头像（`https://a.ppy.sh/{id}`）。

### 3. 任意视频比例自由调节
- **任意偶数分辨率（`360×360` ~ `3840×3840`）**：突破 `16:9` 限制，支持 `9:16` 竖屏（短视频/B站/抖音/Shorts）、`4:3`、`1:1` 方形、`21:9` 超宽、`16:10`、`3:2` 与自定义宽高。
- **短边清晰度档位 & 比例锁定**：按短边自动换算 `480p` / `720p` / `1080p` / `1440p` / `4K`，支持一键交换宽/高与锁定比例。
- **Windows 防限高拉伸护栏**：内置 Win32 `SWP_NOSENDCHANGING` 保护与等比视口/中心裁切机制，在 1080p 屏幕上导出竖屏视频也绝不拉伸变形。

### 4. 最高 8 路同屏对比（每路参数完全独立）
- **2–8 槽位完全独立配置**：每个槽位都可单独设置回放、客户端源、皮肤（`.osk`/目录/已安装）、角标标题、Classic 计分、背景暗度/模糊、故事板/视频、Mania 下落速度与方向、HUD/结算开关、独立音量/偏移及独立 Tosu 主题/开关。
- **10 种排版布局**：智能自适应网格、`1×N` 横向一字排开、`N×1` 纵向叠放、`2×2` / `3×2` / `4×2` / `2×4` 网格、左侧主画面、顶部主画面与右下角画中画。
- **帧级起跳同步 & 自适应并发**：通过 FFmpeg `-/filter_complex` 滤镜脚本将每槽位裁切起点精确对齐到整数帧边界（`trim=start_frame=...` + 统一 `fps`）并应用高帧率稳定性参数，按本机 CPU/内存自适应并发渲染，支持单路音频、全部混合或奇偶双声道分离。

### 5. 社区审美类 Tosu 插件（自由拖拽 + 比例自适应 + 透明度精调）
- **7 套社区风格主题**：`Argon Lazer`（默认竞技风）、`Acrylic Pill`（圆润毛玻璃）、`Tosu Minimal`（透明悬浮极简）、`Stream Dock`（主播信息条）、`Sakura Glass`（樱雾柔粉）、`Neon Cyber`（赛博霓虹）、`Clean Light`（晴空浅色）。
- **7 大实时数据组件**：
  - **谱面段位与难度面板**（集成 SunnyXxy Star-Rating-Rebirth 与 `osumania_map_analyser` 社区开源算法，支持 4K/6K/7K RC & LN 段位、5 档难度程度 `low`~`high`、键型聚类与 BPM/占比/SV/Vibro 识别、参数化模组与四维数据）
  - **实时段位监控（Live Dan）**（基于滑动高斯加权 90 分位难度的全曲实时 RC/LN 段位走势、5 档进度条与 sparkline 播放指针）
  - **UR 与击打误差条**（实时 UR/cvUR、带正负号平均偏差、圆角分色窗口与淡出刻度）
  - **实时 PP 与分色判定计数**（基于 `DifficultyCalculator.CalculateTimed` 的实时 PP / FC PP 与 MAX/300/200/100/50/Miss 色点统计）
  - **难度密度曲线（Strain Graph）**（已播高亮/未播暗化柱状图 + 实时播放指针）
  - **实时按键速率（KPS Monitor）**（等宽数字、峰值、总击打数与动态活动条）
  - **自定义键位与 KPS 显示（Key Overlay）**（用户自定义键位标签及 4K/7K/Std/Taiko 快捷预设、可选滚动按键轨迹、单键累计计数及 Live/Peak/Avg KPS 与总按键数）
- **交互式拖拽画布**：与当前视频比例同步的可视化拖拽编辑（支持磁吸对齐，按住 `Shift` 自由微调；选中指示改为四角 L 形角标，未选中或 `0%` 边框时不再残留多余矩形框），画布上方提供 **7 组件独立快捷显隐开关条（含 `全显 / 全隐`）**，支持切换 **4 套 osu!lazer 内置字体（`Torus`、`Torus Alternate`、`Inter`、`Venera`）**，内置 `默认均衡`、`竖屏 9:16`、`Mania 左右对称`、`底栏极简` 布局预设；支持独立调节 **整体不透明度、卡片背景透明（可降至 0%）、全局及单组件独立边框透明度（`0%–100%` 或「跟随全局」——圆角模式 `0%` 背景下仍可完整显示外边框，`0px` 直角模式采用像素对齐 4 边直角框）、圆角半径、全局/单组件独立缩放（`0.50x–2.00x`）与单组件独立透明度**，切换视频比例后组件自动适配防出界。

### 6. 现代化毛玻璃 Rust 矢量 GUI
- **6 大导航页面**：`谱面与成绩库`、`快速渲染室`、`同屏对比`、`Tosu 插件`、`批量队列`、`外观与设置`。
- **4 套毛玻璃主题**：`曜石琉璃`、`樱雾冰晶`、`极光冰蓝`、`晴空毛玻璃`（WCAG AA 对比度），可自定义强调色、玻璃透明度、圆角、缩放比例；矢量进度条与预览画布外边框不裁切、严格遵循 `ScrollArea` 裁剪边界，窄窗口自动折叠侧边栏。
- **自适应性能档位、完成自动移出队列 & 配置记忆**：支持 **急速 Turbo**（GPU `NVENC`/`QSV`/`AMF` 或 CPU 多核 + 硬件自适应多任务并发）、**均衡**、**低占用**（`BelowNormal` 限线程低扰动）。批量队列任务完成后自动移出并同步其他并行任务索引，不再残留已完成项。所有设置自动保存至 `%APPDATA%\OsuReplayStudio\settings.json`。

## 运行环境

- **操作系统**：Windows 10/11（x64）
- **osu!lazer**：本地已安装（默认 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（或 .NET 10 SDK）
- **FFmpeg**（确保 `ffmpeg` 与 `ffprobe` 已加入 `PATH`）
- *（可选）* 本地安装 **osu!stable** 以启用双端谱面库与 Classic 回放浏览

## 快速使用（便携分发包）

1. 在 [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases) 下载 `OsuReplayStudio-v2.1.8-win-x64.zip`。
2. 解压到任意文件夹。
3. 双击运行 `osu_replay_studio.exe`。
4. 可直接在 **谱面与成绩库** 按三级层级浏览曲绘与成绩，一键导出、加入 **批量队列** 或发送至 **同屏对比（1–8 号槽位）**，也可以直接拖入 `.osr` / `.osk` / `.osu` / `.osz` 文件。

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
