<div align="center">

# osu! Replay Video Studio

[English](README.md) · [简体中文](README.zh-CN.md) · **日本語**

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

ローカルにインストールされた **osu!lazer エンジン**（`osu.Framework` + `osu.Game` + 全 4 モード）を直接組み込み、**osu! リプレイ（`.osr`）を滑らかなゼロジッター高画質動画へ出力**する Windows デスクトップツールです。モダンな **グラスモーフィズム Rust ベクター GUI（`eframe`/`egui`）** を備えています。

[v2.1.9 の新機能](#v219-の新機能) · [エンコード＆120fps ガイド](#エンコードバックエンド--120fps-安定出力ガイド) · [主な機能](#主な機能) · [クイックスタート](#クイックスタート配布版) · [ソースからのビルド](#ソースからのビルド)

</div>

---

## v2.1.9 の新機能

| 領域 | 改善内容 |
| --- | --- |
| **120fps 再生カクつきの根本修正** | `libx264` に `force-cfr=1:nal-hrd=vbr:open-gop=0` を明示設定し（H.264 VUI `fixed_frame_rate_flag=1`・`nal_hrd_parameters_present_flag=1`）、MP4 タイムベースを `fps×1000`（120fps 時 `1/120000`）、`-max_interleave_delta 0` による密な音画インターリーブへ統一。Windows/DXVA/ブラウザ再生時の VFR 誤判定によるフレーム落ちを解消。 |
| **x264 スレッド上限 & 120fps VBV 最適化** | 自動スレッド時の `libx264` フレームスレッド数を `<= 16`（`lookahead_threads <= 4`）へ制限し、Turbo 時の暗黙の `medium → fast` プリセット降格を廃止（UI 設定を厳守）。120fps 時は `rc-lookahead=60`（`0.5s`）・1.5 秒 VBV（1080p120 時 `50M/75M`）・`qcomp=0.65:ipratio=1.30:crf-max`・1 秒クローズド GOP（`-g 120`・`ref=2`・`-bf 0`）を適用。 |
| **正確な BT.709 色空間変換** | `scale=out_color_matrix=bt709:out_range=tv` による RGB→YUV420p 変換と `colorprim/transfer/colormatrix=bt709` を併用し、実際の変換行列と SPS 色タグ（`1/1/1`）を完全一致。 |
| **Tosu サブステップ間引き＆描画最適化** | `TosuOverlayContainer` の UI 更新を描画直前の最終サブステップのみへ間引き（未変更テキストをキャッシュし全 7 ウィジェット有効時の 120fps 書き出しを約 2.2 倍高速化）。`Balanced` モードでの 16 フレーム非同期パイプ有効化、長時間譜面のドリフト解消、動画ノードキャッシュ、同時比較出力への同期適用を実施。 |

---

## エンコードバックエンド & 120fps 安定出力ガイド

| バックエンド | エンコーダ | 120fps 再生の滑らかさ・容量 | GPU 競合 | おすすめ用途 |
| --- | --- | --- | --- | --- |
| **CPU マルチコア** *（既定・推奨）* | `libx264` / `libx265` | 非常に安定したレート制御・軽量（100 秒 1080p120 CRF 18 で約 70 MB） | なし（GPU は OpenGL 描画に専念、CPU が圧縮） | **1080p120 / 60fps の通常書き出し**、YouTube / Bilibili 投稿 |
| **GPU ハードウェア** *（任意）* | `h264_nvenc` / `hevc_nvenc` / `QSV` / `AMF` | 高いエンコード速度、VBR で容量は大きめ（利用不可時は CPU へ自動フォールバック） | OpenGL オフスクリーン描画と同一 GPU を共有 | 素早い確認用出力、`1440p` / `4K` 一括バッチ処理 |

> [!TIP]
> **120fps 推奨設定**：`1920×1080` · `120 fps` · 速度モード **Turbo** · バックエンド **CPU マルチコア** · `libx264` · `CRF 18`。`force-cfr=1`・`nal-hrd=vbr`・`-bf 0`・1 秒クローズド GOP（`-g 120`）・`threads<=16`・完全 `BT.709` 変換が自動適用されます。

---

## 主な機能

### 1. osu!lazer エンジン直結 & デュアルクライアント対応
- **ゲーム内とピクセル単位で一致**：`OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard`、`SoloResultsScreenV2` を再利用し、球体/バー系スキン・ヒットライティング・動画/ストーリーボード背景・スキン対応リザルト画面 V2 を忠実に再現。
- **3 種のスコア計算方式（`v1` / `v2` / `v3 lazer`）と表示形式**：**スタジオ**・**キュー**・**同時比較（スロット別）** で **スコア規則（`Auto` / `v1` / `v2` / `v3`）** と **スコア表示形式（`規則追従` / `標準化 100万` / `Classic`）** を独立切替可能。実判定譜面に厳密バインドされた osu!mania v1 LN 統合判定（二重カウントによる `1,000,000` オーバーフロー修正）、`DT`/`HT`/カスタム速度 `SpeedMultiplier` 連動判定幅、黄彩/MAX の 100% 精度に対応。`v1` / `v2` 時は `osu!lazer` 風リーダーボードと HUD を自動で非表示化（クラシック `Legacy*` スキン HUD は維持）。
- **ネイティブリアルタイム PP エンジン（強制スコア変更時も PP 不変）**：`PerformancePointsCounter` を全 4 モードで統合。強制スコア変更時も `NativeUnmodifiedPpTracker` が元リプレイの PP を HUD・Tosu・リザルト画面全体で維持。
- **決定論的ゼロジッタークロック & サイレント出力**：フレーム同期 `ManualClock`（`0.000 ms` ジッター）、ポップアップなし・スピーカー無音でバックグラウンド出力。
- **24-bit ロスレス音声 & キー音ミックス**：`ManagedBass` + `BassFx` によるオフライン決定論ミックス（DT/HT/NC 対応）。**元音声コピー / 24-bit FLAC / PCM / ALAC / AAC 320k–192k**（WebM は Opus 256k に自動調整）。

### 2. osu!lazer 風 3 階層ライブラリ & カバーアート表示
- **`osu!lazer` / `osu!stable` 分離ブラウザー**：`osu!lazer`（`client.realm` 読み取り専用）と `osu!stable`（`osu!.db` / `scores.db` / `collection.db` / `Data/r/*.osr`）をゲーム起動中でもロックせず読み込み可能。
- **比率適応カバーアート**：拡張子なしハッシュ画像や `.osu` `[Events]` 背景（JPG/PNG/WebP/BMP）をバックグラウンドデコードし、`object-fit: cover` UV 描画・角丸クリッピング・LRU テクスチャキャッシュで高速表示。
- **3 階層ナビゲーション & 公式検索構文**：**譜面セット一覧 → 難易度一覧 → ローカルスコア一覧**（全スコア表示対応）。`star>`、`ar>=`、`cs`、`od`、`hp`、`bpm`、`keys`、`length`、`status=`、`rank=`、`mod=`、`acc>=`、`pp`、`combo`、`miss`、`player=`、除外 `-7k`、コレクション、並び替え、複数選択キュー登録に対応。
- **パラメータ付き Mod & 2 種のネイティブリザルト**：`DT(1.2x)`・`NC(1.35x)`・`DA(AR9.5/OD9)` 等を表示し、公式 `ArgonSkin`（osu!lazer 風）と `LegacyRankingPanel`（osu!stable 風）の両リザルトに対応。

### 3. 任意のアスペクト比・解像度
- **任意の偶数解像度（`360×360`～`3840×3840`）**：`16:9`、`9:16` 縦動画（Shorts/TikTok）、`4:3`、`1:1`、`21:9`、`16:10`、`3:2`、カスタム `W×H` に対応。
- **短辺基準プリセット & Windows クランプ保護**：`480p`～`4K` 短辺自動計算、ワンクリック `W↔H` 入れ替え、Win32 `SWP_NOSENDCHANGING` ガードにより 1080p 環境でも縦長動画が引き伸ばされません。

### 4. 最大 8 画面同時比較（スロットごとの完全個別設定）
- **2～8 スロットの独立設定**：リプレイ、クライアント種別、スキン、ラベル、スコア規則、背景ディム/ブラー、ストーリーボード/動画、Mania スクロール速度・方向、HUD/リザルト、音量/オフセット、Tosu テーマを個別指定可能。
- **10 種類のレイアウト**：自動グリッド、`1×N`、`N×1`、`2×2` / `3×2` / `4×2` / `2×4`、左メイン、上メイン、右下 PiP（適応並列・単一/ミックス/ステレオ分離音声対応）。

### 5. ドラッグ対応・アスペクト比適応 Tosu 風オーバーレイ
- **7 種類のコミュニティスタイル**：`Argon Lazer`（既定）、`Acrylic Pill`、`Tosu Minimal`、`Stream Dock`、`Sakura Glass`、`Neon Cyber`、`Clean Light`。
- **7 つのリアルタイム指標**：段位・難易度バッジ（SunnyXxy Star-Rating-Rebirth + `osumania_map_analyser` RC/LN 段位・5 段階 `low`〜`high`）、リアルタイム段位モニター（Live Dan）、UR & ヒットエラーバー、リアルタイム PP & 判定カウント、Strain 密度グラフ、KPS モニター、カスタムキーオーバーレイ（4K/7K/Std/Taiko・軌跡・キー別カウント）。
- **インタラクティブ・ドラッグ編集**：スナップガイド付ドラッグ（`Shift` で自由移動）、四隅 L 型選択ブラケット、7 コンポーネント個別切替バー、**4 種の内蔵フォント**（`Torus` / `Torus Alternate` / `Inter` / `Venera`）、レイアウトプリセット、全体・背景（0% 透過）・全体/個別枠線透明度・角丸・個別スケール（`0.50x–2.00x`）調整に対応。

### 6. モダンなグラスモーフィズム Rust GUI
- **6 ページ構成**：ライブラリ / スタジオ / 同時比較 / Tosu プラグイン / キュー / 設定。
- **4 種類のガラステーマ**：`Obsidian Glass`、`Sakura Frosted`、`Arctic Aurora`、`Light Frosted`（WCAG AA）、アクセントカラー・透過率・角丸・UI スケール・狭幅時のサイドバー自動折りたたみに対応。
- **速度モード・完了自動削除キュー**：**Turbo** / **Balanced** / **Low**（`BelowNormal`）。完了項目はキューから自動削除され、設定は `%APPDATA%\OsuReplayStudio\settings.json` に永続化されます。

---

## 動作環境

- **OS**：Windows 10/11 (x64)
- **osu!lazer**：ローカルインストール済（既定 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（または .NET 10 SDK）
- **FFmpeg**（`ffmpeg` と `ffprobe` が `PATH` にあること）
- *（任意）* **osu!stable**（デュアルライブラリ・Classic リプレイ用）

## クイックスタート（配布版）

1. [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases) から `OsuReplayStudio-v2.1.9-win-x64.zip` をダウンロードして解凍します。
2. `osu_replay_studio.exe` を起動します。
3. 3 階層ライブラリから直接出力・キュー追加・比較スロット（`#1–#8`）登録するか、`.osr` / `.osk` / `.osu` / `.osz` ファイルをウィンドウへドラッグ＆ドロップしてください。

## ソースからのビルド

**.NET 10 SDK**、**Rust**（stable MSVC）、**Visual Studio C++ Build Tools** が必要です。

```powershell
# 1. C# レンダラーのビルド (Release)
dotnet build renderer\OsuReplayRenderer\OsuReplayRenderer.csproj -c Release

# 2. Rust ベクター GUI のビルド (Release)
cargo build --release --manifest-path gui\Cargo.toml

# 3. テスト & 検証
cargo test --manifest-path gui\Cargo.toml
powershell -ExecutionPolicy Bypass -File tests\run_verification.ps1

# 4. 起動
powershell -ExecutionPolicy Bypass -File launch.ps1
```

## ライセンス

[MIT License](LICENSE)
