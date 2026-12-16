# 開発の手順

Chainlet をソースからビルド・テスト・梱包する人向け。使い方は [README.md](../README.md)。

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

## ビルドしたものを動かす

```powershell
./build/dotnet/bin/CarlaHost.App/release_win-x64/Chainlet.exe
```

Velopack の Update.exe が無いので、新しい版は探さない（自動更新は Setup で入れたものとポータブル版だけ）。

## テスト

```powershell
./scripts/test.ps1
```

Dummy ドライバでエンジンを起動し、内蔵プラグインのパラメータ操作、OSC での値変更、プロジェクトの保存・読み込み、プラグインフォルダの走査、設定ファイルの読み書きを確認する。音声デバイスは不要。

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
- アンインストールは Windows の「インストールされているアプリ」から行う。設定（README の「設定」のフォルダ）は残る。
- `-ReleaseNotes <ファイル>` で、更新の説明（Markdown）をパッケージに入れる。

## リリース

GitHub Actions で出す。配るものは手元でなく CI で作る（毎回同じ環境で作るため）。

1. `src/CarlaHost.App/CarlaHost.App.csproj` の `<Version>` を上げ、`CHANGELOG.md` の先頭にその版の節（`## <版>`）を足してコミットする
2. `main` を push し、CI（`.github/workflows/ci.yml`：ビルドとテスト）が通るのを待つ
3. `git tag v<版>` → `git push origin v<版>`。`.github/workflows/release.yml` が次を行う
   - タグと csproj の版が同じか、CHANGELOG にその版の節があるかを確かめる（無ければ止まる）
   - ビルドとテスト、前の版のパッケージの取得（差分の更新を作るため）、`pack.ps1`
   - Velopack のファイル（Setup・Portable・パッケージ）と `third-party-sources.zip` を Releases に上げ、CHANGELOG の節を説明にして公開する
4. インストールした Chainlet は、起動の約 10 秒後に GitHub Releases を読んで新しい版を探す（`src/CarlaHost.App/UpdateService.cs`）。リポジトリの URL は `EngineService.SourceUrl`

公開したあとは、タグと Release を消して作り直さない。直すときは次の版を出す。

リポジトリは 2026-12-17 に `khlizard/chainlet` から `tokage-works/chainlet` へ移した。0.5.2 までの Chainlet は古い URL で新しい版を探し、GitHub の転送で届く。**`khlizard/chainlet` という名前のリポジトリを作り直さない**（転送が切れ、古い版が更新できなくなる）。

## 構成

| パス | 内容 |
| --- | --- |
| `engine/carla/` | Carla のソース（下記のコミットを取り込み、Windows 向けに改変） |
| `engine/vcpkg.json` | エンジンの依存ライブラリ（liblo, pkgconf） |
| `src/CarlaHost.Interop/` | エンジン DLL の C# ラッパー |
| `src/CarlaHost.Core/` | 設定・プロジェクト・ファイルの読み書き、プラグインフォルダの走査と VST3 の一覧、ログ、画面の移動の許可、右クリックメニューの絞り込み（WPF 非依存） |
| `src/CarlaHost.App/` | WPF + WebView2 アプリ。画面は `wwwroot/`、メインメニューは `MainMenu.cs`（WPF の標準のメニュー。選べるかと実行は画面の `presenter.js` が決める）、WebView2 のブラウザとしての動作を止める設定は `WebViewGuards.cs`、画面と C# の文言は `wwwroot/i18n/<言語>.json`、C# との通信仕様は `BRIDGE.md` |
| `tests/CarlaHost.Tests/` | xUnit テスト |
| `scripts/` | ビルド・テスト・インストーラー作成（`pack.ps1`）・CHANGELOG の節の取り出し（`changelog.ps1`）のスクリプト。`make-icon.ps1` はアプリのアイコン（`src/CarlaHost.App/app.ico`）を描き直す |
| `docs/` | README の画像と、この文書 |
| `.github/workflows/` | CI（`ci.yml`）とリリース（`release.yml`） |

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
- サブモジュール `source/native-plugins/external`（Carla-Plugins）は取り込んでいない（Chainlet では使わない）
