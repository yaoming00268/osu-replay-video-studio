# osu! Replay Video Studio

[English](README.md) | [简体中文](README.zh-CN.md) | **日本語**

[![Release](https://img.shields.io/github/v/release/yaoming00268/osu-replay-video-studio?style=flat-square&color=ff66ab)](https://github.com/yaoming00268/osu-replay-video-studio/releases)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-4cd6ff?style=flat-square)](https://github.com/yaoming00268/osu-replay-video-studio)
[![License](https://img.shields.io/github/license/yaoming00268/osu-replay-video-studio?style=flat-square)](LICENSE)

ローカルにインストールされた **osu!lazer エンジン**（`osu.Framework` + `osu.Game` + 全 4 モード）を直接組み込み、**osu! リプレイ（`.osr`）を高画質動画へレンダリング**する Windows デスクトップツールです。モダンな **グラスモーフィズム Rust ベクター GUI（`eframe`/`egui`）** を備えています。

## 主な機能（v2.1.8）

### 1. osu!lazer エンジン直結 & デュアルクライアント対応
- **ゲーム内とピクセル単位で一致**：`OsuGameBase`、`ReplayPlayer`、`SkinManager`、`BackgroundScreenBeatmap`、`Storyboard`、`SoloResultsScreenV2` を再利用し、球体/バー系スキン・ヒットライティング・動画/ストーリーボード背景・スキン対応リザルト画面 V2 を忠実に再現。
- **3 種のスコア計算方式（`v1` / `v2` / `v3 lazer`）と表示形式**：**スタジオ**・**キュー**・**同時比較（スロット別）** に枠付きセグメントピルを配置し、**スコア規則（`Auto` / `v1` / `v2` / `v3`）** と **スコア表示形式（`規則追従` / `標準化 100万` / `Classic`）** を独立して切替可能。元リプレイのクライアントに関わらず、**ScoreV1 Classic（`v1`）** / **ScoreV2（`v2`）** / **osu!lazer（`v3`）** でコンボ切れ（cb）・実判定譜面に厳密バインドされた LN 統合判定（二重カウントによる `1,000,000` オーバーフローを修正）・`DT`/`HT`/カスタム速度 `SpeedMultiplier` に連動した判定幅・黄彩/MAX の 100% 精度・スコア・ランク・リザルト画面を再計算します。`v1` / `v2` 時は `osu!lazer` 風リーダーボードと HUD コンポーネントを自動で非表示化し（クラシック `Legacy*` スキン HUD は維持、`v3` / `Auto` は変更なし）、ソース切替による上書きも防止します。
- **osu!lazer ネイティブリアルタイム PP エンジン（強制スコア変更時も PP 不変）**：`PerformancePointsCounter`（`TimedDifficultyAttributes` + `ScoreProcessor.PopulateScore` + `PerformanceCalculator.Calculate` + `SimulateAutoplay` SS PP）を直接統合し、全 4 モードでゲーム内 HUD と一致する高精度な PP・精度表示を実現。強制スコア変更（`v1` / `v2` / `v3`）時も `NativeUnmodifiedPpTracker` が元リプレイの Mod・判定幅で独立追跡し、HUD PP・Tosu ライブ PP・`SoloResultsScreenV2` リザルト PP を改変せず維持します。
- **決定論的ゼロジッタークロック & 高フレームレート安定化**：内部クロックをフレーム同期 `ManualClock` に固定（`0.000 ms` ジッター）し、部分バインド警告と `jitterSpikes` 計測を追加。固定フレームレート（`-fps_mode cfr`）・`BT.709` 色情報・解像度/FPS 連動のビットレート上限（`-maxrate`/`-bufsize`）・`>= 90fps` 時の B フレーム無効化（`-bf 0`、`PTS == DTS`）を適用します。背景動画同期の待機上限を `500ms`（バッファリング時 `1500ms`）へ拡張し、プレビュー保存を全速度モードで非同期化、Turbo パイプキューも `16` フレームに拡大しました。
- **GPU / CPU エンコードバックエンド切替**：**スタジオ** と **設定** から **CPU マルチコア（`libx264`/`libx265`・既定）** と **GPU ハードウェア（`NVENC`/`QSV`/`AMF`）** を明示的に切替可能（利用不可時は自動で CPU へフォールバック通知）。
- **サイレント・バックグラウンド出力**：ポップアップなし・スピーカー無音でレンダリング。
- **24-bit ロスレス音声 & キー音ミックス**：`ManagedBass` + `BassFx` によるオフライン決定論ミックス（DT/HT/NC 対応）。**元音声ストリームコピー / 24-bit FLAC / PCM / ALAC / AAC 320k–192k**（WebM は Opus 256k に自動調整）。

### 2. osu!lazer 風 3 階層ライブラリ & カバーアート表示
- **`osu!lazer` / `osu!stable` 分離ブラウザー**：`osu!lazer`（`client.realm` 読み取り専用）と `osu!stable`（`osu!.db` / `scores.db` / `collection.db` / `Data/r/*.osr`）をゲーム起動中でもロックせず読み込み可能。
- **比率適応カバーアート**：拡張子なしの `osu!lazer` ハッシュ画像や `osu!stable` の `.osu` `[Events]` 背景（JPG/PNG/WebP/BMP）をバックグラウンドでデコードし、`object-fit: cover` UV 描画と角丸クリッピング（引き伸ばし・角はみ出しなし）、LRU テクスチャキャッシュで高速表示。
- **3 階層ナビゲーション**：**譜面セット一覧（カバーアート + 難易度スペクトラム）→ 難易度一覧（ヒーローバナー + ステータスカード）→ ローカルスコア一覧**（全スコア表示も切替可能）。
- **公式検索・フィルター構文**：`star>`、`ar>=`、`cs`、`od`、`hp`、`bpm`、`keys`、`length`、`status=`、`rank=`、`mod=`、`acc>=`、`pp`、`combo`、`miss`、`player=`、除外 `-7k`、フレーズ検索、コレクション、並び替え、ワンクリック出力および複数選択一括キュー登録。
- **パラメータ付き Mod 表示**：スコア一覧・リプレイ概要・オーバーレイ・リザルトでカスタムパラメータ（例：`DT(1.2x)`、`NC(1.35x)`、`HT(0.85x)`、`DA(AR9.5/OD9)`、`WU(1.0->1.5x)`、`RD(#1234)`）を表示し、略称（`mod=dt`）と数値（`mod=1.2x`）の双方で検索可能。
- **2 種のネイティブリザルト画面スタイル**：どちらも osu!lazer 公式コンポーネントを使用——**osu!lazer リザルト** では内蔵 `ArgonSkin` に切替えて純正 Argon Results V2（V2 オフ時は `SoloResultsScreen`）を表示し、**osu!stable リザルト** ではユーザーの `.osk` スキン（既定時は `DefaultLegacySkin`）を維持したまま公式 `LegacyRankingPanel` を表示します。
- **ローカルリーダーボード & アバター**：ローカルスコアと実プレイヤーアバター（`https://a.ppy.sh/{id}`）を取得・キャッシュしてゲーム内左側に表示。

### 3. 任意のアスペクト比・解像度
- **任意の偶数解像度（`360×360`～`3840×3840`）**：`16:9` だけでなく、`9:16` 縦動画（Shorts/TikTok）、`4:3`、`1:1` 正方形、`21:9` ウルトラワイド、`16:10`、`3:2`、カスタム `W×H` に対応。
- **短辺基準プリセット & 縦横切替**：`480p` / `720p` / `1080p` / `1440p` / `4K`、比率ロック、ワンクリック `W↔H` 入れ替え。
- **Windows クランプ保護**：Win32 `SWP_NOSENDCHANGING` ガードと等比フォールバックにより、1080p モニター上でも縦長動画が引き伸ばされません。

### 4. 最大 8 画面同時比較（スロットごとの完全個別設定）
- **2～8 スロットの独立設定**：各スロットごとにリプレイ、クライアント種別、スキン（`.osk`/フォルダ/登録済）、ラベル、Classic スコア、背景ディム/ブラー、ストーリーボード/動画、Mania スクロール速度・方向、HUD/リザルト、音量/オフセット、Tosu テーマ/ON-OFF を独立して指定可能。
- **10 種類のレイアウト**：自動グリッド、`1×N` 横並び、`N×1` 縦並び、`2×2` / `3×2` / `4×2` / `2×4`、左メイン、上メイン、右下 PiP。
- **フレーム精度同期 & 適応型並列実行**：FFmpeg `-/filter_complex` スクリプトで各スロットの開始位置を整数フレーム境界（`trim=start_frame=...` + 統一 `fps`）に揃え、高フレームレート安定化オプションを適用して高速合成（単一/ミックス/ステレオ分離音声対応）。

### 5. ドラッグ対応・アスペクト比適応 Tosu 風オーバーレイ
- **7 種類のコミュニティスタイル**：`Argon Lazer`（デフォルト）、`Acrylic Pill`、`Tosu Minimal`、`Stream Dock`、`Sakura Glass`、`Neon Cyber`、`Clean Light`。
- **7 つのリアルタイム指標**：
  - 段位・難易度バッジ（SunnyXxy Star-Rating-Rebirth + `osumania_map_analyser` RC/LN 段位・5 段階 `low`〜`high`・譜面傾向クラスタ/BPM/比率/SV/Vibro 判定）
  - リアルタイム段位モニター（Live Dan：ガウス重み付き 90 パーセンタイル移動窓の RC/LN 段位推移とスパークライン）
  - UR & ヒットエラーバー（符号付き平均オフセット・色分け判定窓）
  - リアルタイム PP & 色分け判定カウント
  - Strain 密度グラフ & プレイヘッド
  - KPS モニター
  - カスタマイズ可能なキーオーバーレイ（4K/7K/Std/Taiko プリセット・スクロール軌跡・キー別カウント・Live/Peak/Avg KPS）
- **インタラクティブ・ドラッグ編集**：動画比率に同期したキャンバス上で直接ドラッグ配置（スナップガイド付、`Shift` で自由移動；選択表示を四隅の L 型ブラケットに変更し、非選択時や `0%` 枠線時に不要な枠が残らない設計）、**7 コンポーネント個別表示切替バー（全表示/全非表示）**、**4 種の内蔵フォント（`Torus` / `Torus Alternate` / `Inter` / `Venera`）**、レイアウトプリセット、**全体/背景（0% 透過）/全体・個別枠線透明度（`0%–100%` またはグローバル追従：背景 `0%` でも欠けないネイティブ角丸枠線＋`0px` 四辺シャープ枠線）/角丸/全体・個別スケール（`0.50x–2.00x`）/個別透明度**を細かく調整可能。

### 6. モダンなグラスモーフィズム Rust GUI
- **6 ページ構成**：ライブラリ / スタジオ / 同時比較 / Tosu プラグイン / キュー / 設定。
- **4 種類のガラステーマ**：`Obsidian Glass`、`Sakura Frosted`、`Arctic Aurora`、`Light Frosted`（WCAG AA 準拠）、アクセントカラー・透過率・角丸・UI スケール調整、`ScrollArea` 内でも途切れないベクタープログレスバーとプレビュー枠線、狭幅ウィンドウでのサイドバー自動折りたたみ。
- **速度モード・完了自動削除キュー & 設定永続化**：**Turbo**（GPU `NVENC`/`QSV`/`AMF` または CPU マルチコア + ハードウェア適応並列）、**Balanced**、**Low**（低負荷 `BelowNormal`）。完了したキュー項目は自動で削除され（並列インデックスも同期維持）、保存済み設定には残りません。設定は `%APPDATA%\OsuReplayStudio\settings.json` に自動保存。

## 動作環境

- **OS**：Windows 10/11 (x64)
- **osu!lazer**：ローカルインストール済（既定 `%LOCALAPPDATA%\osulazer\current`）
- **.NET 10 Runtime**（または .NET 10 SDK）
- **FFmpeg**（`ffmpeg` と `ffprobe` が `PATH` にあること）
- *（任意）* **osu!stable**（デュアルライブラリ・Classic リプレイ用）

## クイックスタート（配布版）

1. [Releases](https://github.com/yaoming00268/osu-replay-video-studio/releases) から `OsuReplayStudio-v2.1.8-win-x64.zip` をダウンロードして解凍します。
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
