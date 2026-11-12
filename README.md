# Chainlet

VST ホスト [Carla](https://github.com/falkTX/Carla) のエンジンを使う、Windows 専用のプラグインホスト。プラグインを順に並べて音を通す。
画面は WebView2（HTML/CSS/JS）、エンジンは Carla の C++ DLL。Carla の OSC 制御をそのまま使える。

## 必要なもの

- Windows 11 (x64)、WebView2 ランタイム
- Visual Studio 2026 または 2022（「C++ によるデスクトップ開発」。同梱の CMake と vcpkg を使う）
- .NET SDK 10
- git（初回ビルド時に pthreads4w を取得する）

## ビルド

```powershell
./scripts/build.ps1               # エンジン DLL + アプリ（Release）
./scripts/build.ps1 -EngineOnly   # エンジン DLL だけ
./scripts/build.ps1 -Clean        # エンジンのビルドフォルダを消してから
```

初回は vcpkg が liblo を取得・ビルドするため数分かかる。生成物はすべて `build/` に出る。

## インストーラー

[Velopack](https://velopack.io/) で作る。`vpk` が必要（`dotnet tool install -g vpk`。アプリが参照する Velopack パッケージと同じ版にする）。

```powershell
./scripts/pack.ps1               # エンジンとアプリをビルドして梱包
./scripts/pack.ps1 -SkipBuild    # エンジン DLL はビルド済みのものを使う
```

- `build/releases/ChainletApp-win-Setup.exe` ができる。実行すると `%LOCALAPPDATA%\ChainletApp` に入り、デスクトップとスタートメニューに「Chainlet」のショートカットができる。管理者権限は不要。
- .NET ランタイムは同梱する。VC++ ランタイムと WebView2 ランタイムは、無ければセットアップ時に入れる。
- 版数は `src/CarlaHost.App/CarlaHost.App.csproj` の `<Version>`。
- コード署名はしていない（初回の実行時に Windows の警告が出る）。
- アンインストールは Windows の「インストールされているアプリ」から行う。設定（下の「設定」のフォルダ）は残る。

## 起動

ビルドしたものをそのまま動かす場合：

```powershell
./build/dotnet/bin/CarlaHost.App/release_win-x64/Chainlet.exe
```

- 画面を表示してからエンジンを開始する（前回のプロジェクトがあれば続けて読み込む。その間は「起動中」と出る）。ドライバの既定は WASAPI、サンプルレートの既定は 48000Hz（失敗したら 44100Hz）。
- 起動に失敗した場合は画面上部に理由が出る。「オーディオ設定」でドライバ（ASIO / WASAPI / DirectSound）、デバイス、サンプルレート、バッファを変える。
- 「オーディオ設定」の「入出力チャンネル」で、ラックの入力 L/R と出力 L/R をデバイスのどのチャンネルにつなぐかを選ぶ（ASIO ではドライバが返すチャンネル名も出る。既定は入力 1/2・出力 1/2。変更はすぐ反映され、エンジンの起動時とプロジェクトを開いたときにも設定どおりにつなぎ直す）。
- 「プラグインを追加」で、プラグインフォルダ内の VST3 / CLAP / VST2 を名前で検索して追加する。空白で区切った語はすべてを含むものだけを出す（例：`ozone eq`）。フォルダは同じ画面で変更できる。
- VST2 と VST3 の両方があるプラグインは VST3 だけを出す（名前で照合する。VST3 が読み取れなかったものは VST2 も出す）。
- VST3 は中身のプラグインを1つずつ一覧に出す（Waves の WaveShell など、1ファイルに複数入っているものも選べる）。初回は各ファイルを別プロセスで読み取るため時間がかかる。結果はキャッシュし、ファイルが変わったときだけ読み直す。
- ラックは上から下の順に処理される。左端の番号が OSC のプラグイン番号になる。
- 各行の ON / OFF で、そのプラグインを有効にするかを切り替える。OFF はバイパス（入力をそのまま次へ流す）。
- 画面上部にラック全体の入力と出力、ラックの各行にそのプラグインの出力の音量ゲージ（L/R、-60〜0 dB）が出る。0 dB に達すると「CLIP」と 2 秒出る。
- 画面上部の「テーマ」で、自動（Windows の設定に従う）/ ライト / ダークを選ぶ。
- プロジェクトは `.chainlet` で保存する。ラック（プラグインとその状態）に加えて、ドライバ、デバイス、サンプルレート、バッファ、入出力チャンネル、OSC の設定（有効・ポート・クライアント名）が入る。
- プロジェクトを開くと、ラックとこれらの設定がファイルの内容に入れ替わる（ドライバなどが今と違えばエンジンを起動し直す）。起動時に前回のプロジェクトを開くときも同じ。テーマとプラグインフォルダは変わらない。
- プロジェクトのデバイスが無いなどでエンジンを起動できなかったときは、「オーディオ設定」を直して「適用」するとラックが復元される。
- Carla の `.carxp` も開ける（ラックだけを読み込み、設定は変えない）。保存すると `.chainlet` になる。

## OSC

既定で UDP / TCP とも 22752 番で待ち受ける（オーディオ設定で変更可）。アドレスは `/<クライアント名>/<プラグイン番号>/<メソッド>`。

```
/Chainlet/0/set_parameter_value 3 0.5   # パラメータ 3 を 0.5 に（実値）
/Chainlet/0/set_active 0                # バイパス
/Chainlet/0/set_volume 1.0
/Chainlet/0/set_parameter_value/3 1  # パラメータ番号をアドレスに入れる形（値は1つ）
```

値を1つしか送れないもの（Stream Deck の OSC Remote など）からパラメータを変えるときは、最後の形を使う。

各パラメータの OSC アドレスは画面に表示され、コピーできる。

## 設定

| 場所 | 内容 |
| --- | --- |
| `%APPDATA%\Chainlet\settings.json` | ドライバ、デバイス、入出力チャンネル、OSC ポート、テーマ、クライアント名、プラグインフォルダ、前回のプロジェクト（設定を変えたときに保存。プロジェクトを開くと、音と OSC の項目はプロジェクトの値で上書きされる） |
| `%LOCALAPPDATA%\Chainlet\WebView2` | WebView2 のデータ |
| `%LOCALAPPDATA%\Chainlet\vst3-classes.json` | VST3 の中身の一覧（キャッシュ。消すと次回に読み直す） |

旧名（`CarlaHostController`）のフォルダが残っている場合は、初回の起動時に `Chainlet` へ名前を変えて引き継ぐ。

## テスト

```powershell
./scripts/test.ps1
```

Dummy ドライバでエンジンを起動し、内蔵プラグインのパラメータ操作、OSC での値変更、プロジェクトの保存・読み込み、プラグインフォルダの走査、設定ファイルの読み書きを確認する。音声デバイスは不要。

## 構成

| パス | 内容 |
| --- | --- |
| `engine/carla/` | Carla のソース（`git subtree --squash` で取り込み、Windows 向けに改変） |
| `engine/vcpkg.json` | エンジンの依存ライブラリ（liblo, pkgconf） |
| `src/CarlaHost.Interop/` | エンジン DLL の C# ラッパー |
| `src/CarlaHost.Core/` | 設定、プラグインフォルダ走査（WPF 非依存） |
| `src/CarlaHost.App/` | WPF + WebView2 アプリ。画面は `wwwroot/`、C# との通信仕様は `BRIDGE.md` |
| `tests/CarlaHost.Tests/` | xUnit テスト |
| `scripts/` | ビルド・テスト・インストーラー作成（`pack.ps1`）のスクリプト。`make-icon.ps1` はアプリのアイコン（`src/CarlaHost.App/app.ico`）を描き直す |
| `DESIGN.md` | 画面の見た目の決定事項 |

## Carla からの主な変更点

- CMake に RtAudio / RtMidi を追加（ASIO / DirectSound / WASAPI、WinMM MIDI）
- MSVC でビルドできるよう、OSC と RtAudio の可変長配列を置き換え
- `CARLA_USE_OSC=ON` で liblo を有効化
- DirectSound のデバイス名を UTF-8 に変換（日本語名の文字化け対策）
- RtAudio の ASIO でチャンネル名（ドライバが返す名前）を取得し、C API `carla_get_external_audio_port_name` で返す
- ラック全体と各プラグインのピーク値を「前回読んでからの最大値」で保持し、C API `carla_read_peaks_hold` で返す（音量ゲージ用）
- VST3 で label（クラス名またはクラス ID）を見て読み込むプラグインを選ぶ（本家は常にファイル内の最初のプラグインを読み込む）
- ラック入力 L の接続先チャンネルが1つずれる不具合を修正
- VST3 / VST2 のプラグイン画面を閉じたら、画面を切り離してウィンドウを破棄する（本家は隠すだけで、閉じた後もプラグインが描画を続けて GPU を使う）
- OSC に `set_parameter_value/<パラメータ番号>` を追加（値1つでパラメータを変えられる）
- ラックで無効（active = 0）のプラグインは、入力をそのまま出力へ流す。モノラルのプラグインでは、有効なときと同じく左の入力を左右に流す（本家は無音になり、後段にも音が届かない）
- Windows の VST3 で `InitDll` / `ExitDll` を任意にする（iZotope など `GetPluginFactory` だけのプラグインを読み込めるようにする）
- lilv 関連のシンボリックリンクを実ファイルに置き換え

## ライセンス

GPL-2.0-or-later。全文は [LICENSE](LICENSE)。

`engine/carla/` は [Carla](https://github.com/falkTX/Carla)（GPL-2.0-or-later）を改変したもの。同梱のサードパーティ製ライブラリは、それぞれのライセンスに従う。
