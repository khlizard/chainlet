# carla-vst-host-controller

VST ホスト [Carla](https://github.com/falkTX/Carla) のエンジンを使う、Windows 専用ホストアプリ。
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

## 起動

```powershell
./build/dotnet/bin/CarlaHost.App/release_win-x64/CarlaHostController.exe
```

- 起動時にエンジンを開始する。ドライバの既定は WASAPI、サンプルレートの既定は 48000Hz（失敗したら 44100Hz）。
- 起動に失敗した場合は画面上部に理由が出る。「オーディオ設定」でドライバ（ASIO / WASAPI / DirectSound）、デバイス、サンプルレート、バッファを変える。
- 「オーディオ設定」の「入出力チャンネル」で、ラックの入力 L/R と出力 L/R をデバイスのどのチャンネルにつなぐかを選ぶ（既定は入力 1/2・出力 1/2。変更はすぐ反映され、エンジンの起動時とプロジェクトを開いたときにも設定どおりにつなぎ直す）。
- 「プラグインを追加」で、プラグインフォルダ内の VST3 / CLAP / VST2 を名前で検索して追加する。フォルダは同じ画面で変更できる。
- VST3 は中身のプラグインを1つずつ一覧に出す（Waves の WaveShell など、1ファイルに複数入っているものも選べる）。初回は各ファイルを別プロセスで読み取るため時間がかかる。結果はキャッシュし、ファイルが変わったときだけ読み直す。
- ラックは上から下の順に処理される。左端の番号が OSC のプラグイン番号になる。
- プロジェクトは Carla 形式（`.carxp`）で保存・読み込みする。

## OSC

既定で UDP / TCP とも 22752 番で待ち受ける（オーディオ設定で変更可）。アドレスは `/<クライアント名>/<プラグイン番号>/<メソッド>`。

```
/Carla/0/set_parameter_value 3 0.5   # パラメータ 3 を 0.5 に（実値）
/Carla/0/set_active 0                # バイパス
/Carla/0/set_volume 1.0
```

各パラメータの OSC アドレスは画面に表示され、コピーできる。

## 設定

| 場所 | 内容 |
| --- | --- |
| `%APPDATA%\CarlaHostController\settings.json` | ドライバ、デバイス、入出力チャンネル、OSC ポート、クライアント名、プラグインフォルダ、前回のプロジェクト（設定を変えたときに保存） |
| `%LOCALAPPDATA%\CarlaHostController\WebView2` | WebView2 のデータ |
| `%LOCALAPPDATA%\CarlaHostController\vst3-classes.json` | VST3 の中身の一覧（キャッシュ。消すと次回に読み直す） |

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
| `src/CarlaHost.Core/` | 設定とプラグインフォルダ走査（WPF 非依存） |
| `src/CarlaHost.App/` | WPF + WebView2 アプリ。画面は `wwwroot/`、C# との通信仕様は `BRIDGE.md` |
| `tests/CarlaHost.Tests/` | xUnit テスト |
| `scripts/` | ビルド・テストのスクリプト |
| `DESIGN.md` | 画面の見た目の決定事項 |

## Carla からの主な変更点

- CMake に RtAudio / RtMidi を追加（ASIO / DirectSound / WASAPI、WinMM MIDI）
- MSVC でビルドできるよう、OSC と RtAudio の可変長配列を置き換え
- `CARLA_USE_OSC=ON` で liblo を有効化
- DirectSound のデバイス名を UTF-8 に変換（日本語名の文字化け対策）
- VST3 で label（クラス名またはクラス ID）を見て読み込むプラグインを選ぶ（本家は常にファイル内の最初のプラグインを読み込む）
- ラック入力 L の接続先チャンネルが1つずれる不具合を修正
- Windows の VST3 で `InitDll` / `ExitDll` を任意にする（iZotope など `GetPluginFactory` だけのプラグインを読み込めるようにする）
- lilv 関連のシンボリックリンクを実ファイルに置き換え

## ライセンス

GPL-2.0-or-later。全文は [LICENSE](LICENSE)。

`engine/carla/` は [Carla](https://github.com/falkTX/Carla)（GPL-2.0-or-later）を改変したもの。同梱のサードパーティ製ライブラリは、それぞれのライセンスに従う。
