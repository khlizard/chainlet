# carla-vst-host-controller

VST ホスト [Carla](https://github.com/falkTX/Carla) のエンジンを使う、Windows 専用ホストアプリ。

現在はエンジンの Windows (MSVC) ビルドを整備中で、アプリ本体はまだない。

## 構成

| パス | 内容 |
| --- | --- |
| `engine/carla/` | Carla のソース（`git subtree --squash` で取り込み、Windows 向けに改変） |
| `engine/vcpkg.json` | エンジンの依存ライブラリ（liblo, pkgconf） |
| `scripts/build.ps1` | エンジンのビルドスクリプト（動作確認前） |
| `Directory.Build.props` | .NET プロジェクト共通設定（出力先を `build/dotnet` に集約） |
| `build/` | ビルド生成物（git 管理外） |
| `AGENTS.md` / `CLAUDE.md` | エージェント向け指示 |
