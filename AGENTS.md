# Chainlet

- Windows 用の VST ホスト。Carla のエンジンを使い、OSC で操作できる
- 使い方・設定は README.md、ビルド・テスト・梱包・リリースの手順は docs/development.md

## 構成

- `engine/carla/`：改変した Carla。`libcarla_standalone2.dll` になる
- `src/CarlaHost.Interop/`：エンジン DLL の C# ラッパー
- `src/CarlaHost.Core/`：設定・プロジェクト・ファイル処理（WPF に依存しない）
- `src/CarlaHost.App/`：WPF + WebView2 のアプリ。画面は `wwwroot/`
  - Tauri でなく .NET にしたのは、C++ のエンジン DLL を P/Invoke で呼び、そのスレッドからのコールバックを受けやすく、画面のスレッドが止まっても WPF のダイアログを出せるから
  - 画面の状態とホストへの要求は `wwwroot/js/presenter.js` だけが持つ。ほかのビューは props で描き、操作を `dispatch` に渡すだけ
  - ブラウザだけで試すときは `wwwroot` を HTTP で配ると `js/mock.js` が仮のホストになる
- `tests/CarlaHost.Tests/`：xUnit のテスト

## コマンド（PowerShell 7）

- ビルド：`pwsh -File scripts/build.ps1`
- テスト：`pwsh -File scripts/test.ps1`
- インストーラー：`pwsh -File scripts/pack.ps1`（Velopack、出力先は `build/releases/`）

## 使うスキル

- 画面（WebView2）は `webview2-app` スキルに従う。作業を始める前に読み込む

## 決まりごと

- コード内の名前は `CarlaHost.*` のまま。製品名だけが Chainlet
- Carla を変えたら、docs/development.md の「Carla からの主な変更点」に書く
- 画面と C# の通信を変えたら、`src/CarlaHost.App/BRIDGE.md` も直す
- 利用者に見える文言（画面・C# のダイアログとエラー）は `src/CarlaHost.App/wwwroot/i18n/<言語>.json` に置き、ja と en を同時に直す。コードに直書きしない（ログの文は日本語のままでよい）
- 使い方・設定を変えたら README.md と README.en.md の両方を、ビルドやリリースの手順を変えたら docs/development.md を直す
- 版を上げたら CHANGELOG.md に節を足す（リリースの説明に使う。節が無いとリリースが止まる）
- インストーラーを作る前に、csproj の `<Version>` を上げる（同じ版数では作れない）
- Chainlet が起動中だとビルドできない。閉じてからビルドする
- ライセンスは GPL-3.0-or-later。第三者のライブラリを足したら `THIRD-PARTY-NOTICES.txt` に書く
