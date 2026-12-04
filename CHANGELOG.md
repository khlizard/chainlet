# 変更履歴 / Changelog

版ごとの変更。リリースの説明には、その版の節を使う。
Changes in each version. The section for a version is used as its release notes.

## 0.5.0

### 日本語

GitHub で公開した最初の版。0.4.1 までは非公開で使っていた。

- 画面とダイアログを英語にも対応した。メニューの「言語」で、自動 / 日本語 / English を選ぶ
- 起動時に GitHub Releases で新しい版を探し、見つかったら画面上部のボタンで更新して起動し直せるようにした（`settings.json` の `checkForUpdates` で止められる）
- 起動時のウィンドウを、画面の作業領域に収めて中央に出すようにした

### English

The first version published on GitHub. Versions up to 0.4.1 were private.

- The window and dialogs are now available in English. Choose Auto / 日本語 / English from Language in the menu
- Chainlet checks GitHub Releases for a new version at startup. If one is found, a button at the top updates and restarts it (turn off with `checkForUpdates` in `settings.json`)
- The window now fits the screen's work area and opens centered
