# Chainlet

VST ホスト [Carla](https://github.com/falkTX/Carla) のエンジンを使う、Windows 専用のプラグインホスト。プラグインを順に並べて音を通す。
画面は WebView2（HTML/CSS/JS）、エンジンは Carla の C++ DLL。プラグインの ON / OFF やパラメータを OSC で操作できる。

English: [README.en.md](README.en.md)

![Chainlet の画面](docs/screenshot.png)

## インストール

[Releases](https://github.com/khlizard/chainlet/releases) から `ChainletApp-win-Setup.exe` を取得して実行する。

- Windows 11 (x64) で動く。管理者権限は不要。`%LOCALAPPDATA%\ChainletApp` に入り、デスクトップとスタートメニューに「Chainlet」のショートカットができる。
- コード署名をしていないので、初回の実行時に Windows の警告（「Windows によって PC が保護されました」）が出る。「詳細情報」から「実行」を選ぶ。
- Windows の「スマート アプリ コントロール」がオンの PC では、署名の無いアプリとして実行を止められることがある。
- VC++ ランタイムと WebView2 ランタイムは、無ければセットアップ時に入る。
- アンインストールは Windows の「インストールされているアプリ」から行う。設定（下の「設定」のフォルダ）は残る。
- インストールせずに使う場合は `ChainletApp-win-Portable.zip` を展開して `Chainlet.exe` を実行する。

既知の制限：

- 画面は日本語と英語。ログ（`chainlet.log`）は日本語だけ。Carla やドライバが返すエラーの文は、訳さずにそのまま出す。
- 使えるのは 64bit（x64）の VST3 / CLAP / VST2 プラグインだけ。32bit のプラグインは読み込めない。

以下の「必要なもの」「ビルド」「インストーラー」は、ソースからビルドする人向け。

## 必要なもの

- Windows 11 (x64)、WebView2 ランタイム
- Visual Studio 2026 または 2022（「C++ によるデスクトップ開発」。同梱の CMake と vcpkg を使う）
- .NET SDK 10 以降
- PowerShell 7（`pwsh`。スクリプトの実行に使う）
- git（初回ビルド時に pthreads4w を取得する）

## ビルド

```powershell
./scripts/build.ps1               # エンジン DLL + アプリ（Release）
./scripts/build.ps1 -EngineOnly   # エンジン DLL だけ
./scripts/build.ps1 -Clean        # エンジンのビルドフォルダを消してから
```

初回は vcpkg が liblo を取得・ビルドするため数分かかる。生成物はすべて `build/` に出る。

リポジトリが Dropbox の中にあるときは、`build/` のうち `releases/` 以外（`dotnet/`、`engine/`、`engine-bin/`、`publish/`、`test-results/`）を同期しない。スクリプトがフォルダを作るときに同期しない印（`com.dropbox.ignored`）を付ける（`scripts/dropbox.ps1`）。`releases/` は過去の版のパッケージ（差分の作成に使う）なので同期したままにする。

## インストーラー

[Velopack](https://velopack.io/) で作る。`vpk` が必要（`dotnet tool install -g vpk --version 1.2.161`。アプリが参照する Velopack パッケージと同じ版にする）。

```powershell
./scripts/pack.ps1               # エンジンとアプリをビルドして梱包
./scripts/pack.ps1 -SkipBuild    # エンジン DLL はビルド済みのものを使う
```

- `build/releases/ChainletApp-win-Setup.exe` ができる。実行すると `%LOCALAPPDATA%\ChainletApp` に入り、デスクトップとスタートメニューに「Chainlet」のショートカットができる。管理者権限は不要。
- .NET ランタイムは同梱する。VC++ ランタイムと WebView2 ランタイムは、無ければセットアップ時に入れる。
- 同じフォルダに `ChainletApp-<版数>-third-party-sources.zip`（ビルド時に取得する pthreads4w と liblo のソース）もできる。Releases にインストーラーと一緒に添付する。
- 配布するファイルに、ビルドした PC のフォルダのパス（ユーザー名を含む）が入っていると、梱包の前に止まる。ビルドでは `engine/chainlet-build.cmake`、`engine/triplets/`、`Directory.Build.props` の `PathMap` でパスを消している。
- 版数は `src/CarlaHost.App/CarlaHost.App.csproj` の `<Version>`。同じ版数のものが `build/releases/` に既にあると、ビルドの前に止まる。作り直すときは版数を上げる。
- Chainlet が起動していると失敗する（ビルド先のファイルを使用中のため）。閉じてから実行する。
- コード署名はしていない（初回の実行時に Windows の警告が出る）。
- アンインストールは Windows の「インストールされているアプリ」から行う。設定（下の「設定」のフォルダ）は残る。

## 起動

ビルドしたものをそのまま動かす場合：

```powershell
./build/dotnet/bin/CarlaHost.App/release_win-x64/Chainlet.exe
```

- 画面を表示してからエンジンを開始する（前回のプロジェクトがあれば続けて読み込む。その間は「起動中」と出る）。ドライバの既定は WASAPI、サンプルレートの既定は 48000Hz（失敗したら 44100Hz）。バッファの「既定」は、ASIO ではドライバの設定画面で選んだ値、ほかのドライバでは 512。
- 遅延を小さくしたいときは ASIO を使う。WASAPI は共有モードで開くため、同じバッファでも ASIO より遅延が大きい。
- 画面左上の「メニュー」に、新規（Ctrl+N）・開く（Ctrl+O）・保存（Ctrl+S）・名前を付けて保存（Ctrl+Shift+S）・オーディオ設定・テーマ・言語・このアプリについて がある。画面上部には「保存」だけを置く。
- 起動に失敗した場合は画面上部に理由が出る。メニューの「オーディオ設定」でドライバ（ASIO / WASAPI / DirectSound）、デバイス、サンプルレート、バッファを変える。
- ASIO のデバイス一覧には、インストールされている ASIO ドライバがすべて出る（つながっていない機器のものも含む）。実際に開くのは選んだドライバだけ。ASIO でデバイスを選んでいないときは、エンジンを起動しない（ほかのドライバを代わりに開かない）。
- 「オーディオ設定」の「入出力チャンネル」で、ラックの入力 L/R と出力 L/R をデバイスのどのチャンネルにつなぐかを選ぶ（ASIO ではドライバが返すチャンネル名も出る。既定は入力 1/2・出力 1/2。変更はすぐ反映され、エンジンの起動時とプロジェクトを開いたときにも設定どおりにつなぎ直す）。
- メニューの「このアプリについて」に、版数とライセンスが出る。同梱のライセンス文書もそこから開ける。
- 起動の約 10 秒後に、GitHub の Releases で新しい版を 1 回だけ探す（インストールした Chainlet だけ。つなぐ先は GitHub だけ）。見つかったら裏でダウンロードし、画面上部に「<版> に更新」が出る。押すと更新して起動し直す（未保存の変更があれば先に確認が出る）。押さずに終了したら、次の起動で新しい版になる。`settings.json` の `checkForUpdates` を `false` にすると探さない。
- 「プラグインを追加」で、プラグインフォルダ内の VST3 / CLAP / VST2 を名前で検索して追加する。空白で区切った語はすべてを含むものだけを出す（例：`ozone eq`）。フォルダは同じ画面で変更できる。
- VST2 と VST3 の両方があるプラグインは VST3 だけを出す（名前で照合する。VST3 が読み取れなかったものは VST2 も出す）。
- VST3 は中身のプラグインを1つずつ一覧に出す（Waves の WaveShell など、1ファイルに複数入っているものも選べる）。初回は各ファイルを別プロセスで読み取るため時間がかかる。結果はキャッシュし、ファイルが変わったときだけ読み直す。
- ラックは上から下の順に処理される。左端の番号が OSC のプラグイン番号になる。ラックが空のとき（有効なプラグインが1つも無いとき）は、入力をそのまま出力へ流す。
- 各行の ON / OFF で、そのプラグインを有効にするかを切り替える。OFF はバイパス（入力をそのまま次へ流す）。
- 画面上部にラック全体の入力と出力、ラックの各行にそのプラグインの出力の音量ゲージ（L/R、-60〜0 dB）が出る。0 dB に達すると「CLIP」と 2 秒出る。
- 画面上部の「入力」「出力」の横の ON / OFF で、ラック全体の入力・出力を切り替える。OFF は無音（バイパスではない）。この状態は保存されず、Chainlet を起動するたびに ON に戻る。オーディオ設定の適用などでエンジンだけを起動し直したときは、そのまま保たれる。
- 画面上部に処理負荷（%）と音切れの回数が出る。音切れの回数は押すと 0 に戻る。
- メニューの「テーマ」で、自動（Windows の設定に従う）/ ライト / ダークを選ぶ。
- メニューの「言語」で、自動（Windows の表示言語が日本語なら日本語、それ以外は英語）/ 日本語 / English を選ぶ。再起動せずに切り替わる。入力欄の検証の文（ブラウザが出すもの）だけは、次の起動から変わる。
- プロジェクトは `.chainlet` で保存する。ラック（プラグインとその状態）に加えて、ドライバ、デバイス、サンプルレート、バッファ、入出力チャンネル、OSC の設定（有効・ポート・クライアント名）が入る。
- プロジェクトを開くと、ラックとこれらの設定がファイルの内容に入れ替わる（ドライバなどが今と違えばエンジンを起動し直す）。起動時に前回のプロジェクトを開くときも同じ。テーマ、言語、プラグインフォルダは変わらない。
- プロジェクトのデバイスが無いなどでエンジンを起動できなかったときは、「オーディオ設定」を直して「適用」するとラックが復元される。
- Carla の `.carxp` も開ける（ラックだけを読み込み、設定は変えない）。保存すると `.chainlet` になる。
- 保存していない変更があると、プロジェクト名の後ろに「（未保存の変更あり）」と出る。その状態で「新規」「開く」を選ぶか、ウィンドウを閉じると、確認が出る。OSC で届いた変更（ON / OFF やパラメータ）は、その場の操作として扱い、未保存の変更には数えない。プラグインの画面の中だけで完結する変更は、プラグインが知らせてこない場合は検出できない。
- 同時に起動できるのは1つだけ。2つ目を起動すると、動いている方のウィンドウが前に出る。

### 読み込み中に落ちた・固まったとき

プラグインやドライバが Chainlet ごと落ちた場合、その場では止められない。そのため、読み込みの途中経過を記録しておき、次の起動で立て直す。対象は、起動、プロジェクトを開く、オーディオ設定の適用、プラグインの追加、オーディオ設定でのデバイスの読み取り。

- 途中で落ちた場合、次の起動で、どこで止まったかが出る。
  - プラグインの読み込み中なら「このプラグインを外して開く」「プロジェクトを開かずに起動する」「そのまま開く」から選ぶ。外した状態は、保存するまでプロジェクトのファイルには反映されない。
  - オーディオデバイスを開く途中なら「エンジンを起動せずに開く」「もう一度試す」から選ぶ。エンジンを起動しなかった場合は、「オーディオ設定」で確認して「適用」すると、プロジェクトのラックも読み込まれる。
- 読み込みが 30 秒以上進まない場合は、ダイアログが出る。「待つ」か、「終了して、このプラグインを外して起動し直す」などを選ぶ。終了を選ぶと、Chainlet が自動で起動し直す。
- 落ちたモジュールが Windows の記録（イベントログ）にあれば、`chainlet.log` に書く。
- 30 秒は、環境変数 `CHAINLET_HANG_SECONDS`（1〜3600）で変えられる（動作確認用）。

## OSC

既定で UDP / TCP とも 22752 番で待ち受ける（オーディオ設定で変更可）。アドレスは `/<クライアント名>/<プラグイン番号>/<メソッド>`。

受け付けるのは、既定ではこの PC から送られた OSC だけ。タブレットなど他の機器から操作するときは、「オーディオ設定」の「他の機器からの OSC を受け付ける」をオンにする（同じネットワークの誰でも操作できるようになる）。

```
/Chainlet/0/set_parameter_value 3 0.5   # パラメータ 3 を 0.5 に（実値）
/Chainlet/0/set_active 0                # バイパス
/Chainlet/0/set_volume 1.0
/Chainlet/0/set_parameter_value/3 1  # パラメータ番号をアドレスに入れる形（値は1つ）
/Chainlet/0/toggle_active               # プラグインの ON / OFF を押すたびに切り替える
/Chainlet/0/toggle_parameter/3          # パラメータ 3 を押すたびに切り替える（最小値と最大値の間）
/Chainlet/input/set_active 0            # ラックの入力を OFF（無音）。1 で ON
/Chainlet/output/set_active 0           # ラックの出力を OFF（無音）。1 で ON
/Chainlet/input/toggle_active           # 入力を押すたびに切り替える（output も同じ）
```

`toggle_active` と `toggle_parameter` は、引数なしか 0 以外の値で切り替える。値 0 は無視する（押したときに 1、離したときに 0 を送るボタンで2回切り替わらないようにするため）。

値を1つしか送れないもの（Stream Deck の OSC Remote など）からパラメータを変えるときは、最後の形を使う。数値は整数・小数・真偽値のどれで送ってもよい。NaN と無限大、整数でないパラメータ番号、読み取り専用のパラメータへの書き込みは無視する。

各パラメータの OSC アドレスは画面に表示され、コピーできる。

## 設定

| 場所 | 内容 |
| --- | --- |
| `%APPDATA%\Chainlet\settings.json` | ドライバ、デバイス、入出力チャンネル、OSC ポート、他の機器からの OSC を受け付けるか、テーマ、言語（`language`：`auto` / `ja` / `en`）、新しい版を探すか（`checkForUpdates`：`true` / `false`）、クライアント名、プラグインフォルダ、前回のプロジェクト（設定を変えたときに保存。プロジェクトを開くと、音と OSC の項目はプロジェクトの値で上書きされる）。壊れていたら `settings.<日時>.bad.json` に移して既定の設定で起動し、画面に知らせる。読めなかった（ほかのプログラムが使用中など）ときは既定の設定で起動し、その回は保存しない |
| `%LOCALAPPDATA%\Chainlet\WebView2` | WebView2 のデータ |
| `%LOCALAPPDATA%\Chainlet\vst3-classes.json` | VST3 の中身の一覧（キャッシュ。消すと次回に読み直す） |
| `%LOCALAPPDATA%\Chainlet\loading.json` | 読み込みの途中経過。読み込みの間だけ置き、終わったら消す。次の起動で残っていれば、前回は途中で終わったと判断する |
| `%LOCALAPPDATA%\Chainlet\logs\` | ログ。`chainlet.log`（起動、エンジンの起動結果、プロジェクトの開く・保存、エラー）と `engine.log`（Carla エンジンの出力）。起動時に 1 MB を超えていたら `.old` に回す |

旧名（`CarlaHostController`）のフォルダが残っている場合は、初回の起動時に `Chainlet` へ名前を変えて引き継ぐ。

## テスト

```powershell
./scripts/test.ps1
```

Dummy ドライバでエンジンを起動し、内蔵プラグインのパラメータ操作、OSC での値変更、プロジェクトの保存・読み込み、プラグインフォルダの走査、設定ファイルの読み書きを確認する。音声デバイスは不要。

## 構成

| パス | 内容 |
| --- | --- |
| `engine/carla/` | Carla のソース（下記のコミットを取り込み、Windows 向けに改変） |
| `engine/vcpkg.json` | エンジンの依存ライブラリ（liblo, pkgconf） |
| `src/CarlaHost.Interop/` | エンジン DLL の C# ラッパー |
| `src/CarlaHost.Core/` | 設定・プロジェクト・ファイルの読み書き、プラグインフォルダの走査と VST3 の一覧、ログ、画面の移動の許可（WPF 非依存） |
| `src/CarlaHost.App/` | WPF + WebView2 アプリ。画面は `wwwroot/`、画面と C# の文言は `wwwroot/i18n/<言語>.json`、C# との通信仕様は `BRIDGE.md` |
| `tests/CarlaHost.Tests/` | xUnit テスト |
| `scripts/` | ビルド・テスト・インストーラー作成（`pack.ps1`）のスクリプト。`make-icon.ps1` はアプリのアイコン（`src/CarlaHost.App/app.ico`）を描き直す |
| `docs/` | README の画像 |

## Carla からの主な変更点

元にしたのは [falkTX/Carla](https://github.com/falkTX/Carla) のコミット `97a9e0740baf6df2df942495c02532a624c44682`。変更は 2026 年 11 月に行った。

- RtAudio に同梱の ASIO SDK を 2.3.4（GPLv3 で利用できる版）に差し替え
- CMake に RtAudio / RtMidi を追加（ASIO / DirectSound / WASAPI、WinMM MIDI）
- MSVC でビルドできるよう、OSC と RtAudio の可変長配列を置き換え
- `CARLA_USE_OSC=ON` で liblo を有効化
- DirectSound のデバイス名を UTF-8 に変換（日本語名の文字化け対策）
- RtAudio の ASIO でチャンネル名（ドライバが返す名前。UTF-8 に変換）を取得し、C API `carla_get_external_audio_port_name` で返す
- ラック全体と各プラグインのピーク値を「前回読んでからの最大値」で保持し、C API `carla_read_peaks_hold` で返す（音量ゲージ用）
- VST3 で label（クラス名またはクラス ID）を見て読み込むプラグインを選ぶ（本家は常にファイル内の最初のプラグインを読み込む）
- ラック入力 L の接続先チャンネルが1つずれる不具合を修正
- VST3 / VST2 のプラグイン画面を閉じたら、画面を切り離してウィンドウを破棄する。VST3 は画面のオブジェクトも解放し、次に開くとき作り直す（本家は隠すだけで、閉じた後もプラグインが描画を続けて GPU を使う）
- OSC に `set_parameter_value/<パラメータ番号>` を追加（値1つでパラメータを変えられる）
- OSC の数値の引数を、整数・小数・真偽値のどれでも受け付ける（本家は型が1つでも違うと無視する）
- OSC に `toggle_active`、`toggle_parameter/<パラメータ番号>` と、ラック全体の入力・出力を切り替える `input/…` `output/…` を追加。C API は `carla_set_rack_active` / `carla_get_rack_active`
- C API `carla_set_log_file`（エンジンの標準出力・標準エラーをファイルへ向ける）と `carla_is_handling_osc`（OSC の処理中かどうか）を追加
- エンジンオプション `ENGINE_OPTION_OSC_LOCAL_ONLY` を追加（この PC 以外からの OSC を無視する。本家はどこからでも受け付ける）
- ラックに有効なプラグインが1つも無いときは、入力をそのまま出力へ流す（本家は無音）
- RtAudio の ASIO で、デバイスを名前で探すときにドライバを読み込まない（本家は一覧を作ったりデバイスを探したりするたびに、すべての ASIO ドライバを読み込む。つながっていない機器のドライバで落ちたり固まったりする）。選んだ ASIO デバイスが使えないとき、またはデバイスを選んでいないときは、ほかのドライバで代わりに起動せず失敗にする。ASIO のドライバ名は UTF-8 に変換する。ASIO で音を出している間は、一覧や情報の取得で動作中のドライバを解放しない
- プロジェクトの読み込み中に、プラグインごとに読み込み始めを知らせるエンジンの通知 `ENGINE_CALLBACK_PROJECT_LOAD_PLUGIN_STARTED` を追加（落ちた・固まったプラグインを特定するため）
- ラックで無効（active = 0）のプラグインは、入力をそのまま出力へ流す。モノラルのプラグインでは、有効なときと同じく左の入力を左右に流す（本家は無音になり、後段にも音が届かない）
- Windows の VST3 で `InitDll` / `ExitDll` を任意にする（iZotope など `GetPluginFactory` だけのプラグインを読み込めるようにする）。`InitDll` が失敗を返したら読み込まない
- VST3 で、保存したクラス名が見つからなくても、音声のクラスが1つだけならそれを読み込む（プラグインの更新でクラス名が変わった場合のため）
- ラック全体の入力・出力の ON / OFF を、エンジンを止めても覚えておき、次の起動で音が出る前に適用する
- OSC で NaN・無限大、整数でないパラメータ番号、読み取り専用のパラメータへの書き込みを無視する。1回の処理で受け取る OSC の件数に上限（256 件）を付ける
- `CARLA_USE_OSC=ON` で liblo が見つからないときは、CMake をエラーで止める（OSC の無いエンジンを誤って作らない）
- MSVC でビルドしたときの処理負荷（DSP load）の計算を修正（本家はミリ秒の時刻をマイクロ秒として扱い、負荷がほぼ 0% になる）
- エンジンオプション `ENGINE_OPTION_AUDIO_BUFFER_SIZE` に 0 を渡せるようにする。ASIO ではドライバが推奨するバッファサイズで開き、ほかのドライバでは 512 として扱う
- lilv 関連のシンボリックリンクを実ファイルに置き換え

## ライセンス

Copyright (C) 2026 とかげ (khlizard)

GPL-3.0-or-later（GNU General Public License バージョン 3、またはそれ以降）。全文は [LICENSE](LICENSE)。無保証。

- `engine/carla/` は [Carla](https://github.com/falkTX/Carla)（Copyright (C) Filipe Coelho、GPL-2.0-or-later）を改変したもの。ここでは GPL バージョン 3 の条件で使う。
- 同梱しているソフトウェアと、それぞれのライセンス・著作権表示は [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) にまとめた。インストーラーにも同じ文書が入る。
- 配布しているインストーラーに対応するソースは、このリポジトリの同じ版数のタグ（例：`v0.4.1`）と、同じ版の Releases に添付した `ChainletApp-<版数>-third-party-sources.zip`。
- ASIO は Steinberg Media Technologies GmbH の商標およびソフトウェア。VST は Steinberg Media Technologies GmbH の商標。
