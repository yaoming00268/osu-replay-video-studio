# osu!lazer Replay Video Studio

[English](README.md) | [简体中文](README.zh-CN.md) | **日本語**

ローカルにインストールされた **osu!lazer エンジン**（`osu.Framework` + `osu.Game` + 全 4 モード）を直接利用し、**osu! リプレイ（`.osr`）を高品質動画へ変換**する Windows デスクトップアプリです。UI は **Rust + ベクター描画 GUI（`eframe`/`egui`）** で構築されています。

## 主な機能

- **osu!lazer エンジン直接統合**：`OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard`、`SoloResultsScreenV2` をそのまま再利用。スキン適用後のリザルト画面やノーツ見た目までゲーム内と完全に一致します。
- **全 4 モード対応**：`osu!`、`osu!taiko`、`osu!catch`、`osu!mania`（コンバート譜面対応）。
- **決定論的ゼロジッタークロック**：`FramedBeatmapClock` 内部のリアルタイム時計を固定ステップ `ManualClock` に置き換え（実測 `maxFrameJitter = 0.000 ms`）、背景動画デコードや描画速度変動によるカクつきを解消します。
- **バックグラウンドサイレント描画**：オフスクリーン描画によりポップアップウィンドウを表示せず、レンダリング中のスピーカー出力もミュートされます。
- **osu!lazer & osu!stable 両対応**：`osu!lazer`（`client.realm` 読み取り専用スナップショット + `files/`）と `osu!stable`（`osu!.db` + `scores.db` + `Songs/` + `Skins/`）から譜面・スキン・ローカルスコアを取得可能。ドラッグ＆ドロップにも対応。
- **ローカルランキング & アバター表示**：ローカルスコアを左側のゲーム内リーダーボードに表示し、プレイヤーアバター（`https://a.ppy.sh/{id}`）を自動取得・ディスクキャッシュします。
- **背景動画・ストーリーボード設定**：静止画／動画背景の暗さ（`0%–100%`）、ぼかし、ブレイク時明化、動画／SB 表示切替に対応。
- **osu!mania 設定**：スクロール速度（`1.0–40.0`）およびスクロール方向（`Down` / `Up`）を調整可能。
- **24-bit ロスレス音声 & キー音ミキシング**：`ManagedBass` + `BassFx` によるオフライン決定論的ミキシング（DT/HT/NC 対応）。マスター／BGM／キー音音量・オフセット調整に加え、**原曲コピー／24-bit FLAC／24-bit PCM・ALAC／512k〜192k AAC** を選択可能（WebM は自動で Opus 256k に最適化）。
- **適応型スピードモード & 並列バッチキュー**：**急速**（GPU `NVENC`/`QSV`/`AMF` または CPU マルチコア + 非同期パイプ + PC 環境に応じた自動並列数制御）、**均衡**、**低速**（`BelowNormal` 低優先度・スレッド制限）の 3 モードを搭載。複数 `.osr` の一括ドロップ＆共通設定でのキュー出力に対応。
- **設定の自動保存**：終了時に全パラメータとキューを `%APPDATA%\OsuReplayStudio\settings.json` に自動保存し、次回起動時に復元します。

## 動作環境

- **OS**：Windows 10/11（x64）
- **osu!lazer**：ローカルインストール済み（既定 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（または .NET 10 SDK）
- **FFmpeg**（`ffmpeg` / `ffprobe` が `PATH` に含まれていること）

## クイックスタート（配布版）

1. [Releases](../../releases) から `OsuReplayStudio-v1.0.0-win-x64.zip` をダウンロードします。
2. 任意のフォルダへ展開します。
3. `osu_replay_studio.exe` を起動します。
4. `.osr` リプレイや `.osk` スキンをドラッグ＆ドロップし、設定を調整してエクスポートします。

## ソースからのビルド

**.NET 10 SDK**、**Rust**（MSVC ツールチェーン）、**Visual Studio C++ Build Tools** が必要です。

```powershell
# 1. C# レンダラーのビルド (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. Rust ベクター GUI のビルド (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. 起動
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## ライセンス

[MIT License](LICENSE)
