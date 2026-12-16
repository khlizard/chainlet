# 変更履歴 / Changelog

版ごとの変更。リリースの説明には、その版の節を使う。
Changes in each version. The section for a version is used as its release notes.

## 0.5.2

### 日本語

- 「プラグインを追加」の一覧でファイルのパスをドラッグすると、文字が選択される不具合を直した。ダイアログの見出しやメニューの文字も選択されないようにした（エラー文、フォルダのパス、OSC アドレスなどは今までどおり選択してコピーできる）
- 入力欄に、ブラウザの入力候補やパスワードの保存が出ないようにした
- タッチの横スワイプで、ブラウザの「戻る」「進む」が動かないようにした
- 画面へのファイルのドロップを受け付けないようにした（もともと何も起きない操作）

### English

- Fixed text being selected when dragging a file path in the Add Plugin list. Headings and menu text in dialogs can no longer be selected either (error messages, folder paths, OSC addresses and similar text can still be selected and copied)
- Text boxes no longer show the browser's autofill suggestions or offer to save passwords
- Horizontal touch swipes no longer trigger the browser's Back and Forward
- The window no longer accepts dropped files (dropping a file never did anything)

## 0.5.1

### 日本語

アプリの動作は 0.5.0 と同じ。自動更新を確かめるために出した版。

- 同梱の THIRD-PARTY-NOTICES.txt に WPF（.NET に含まれる画面の部品）を足した
- 同じ文書で、Carla からの変更点の場所を docs/development.md に直した

### English

The app works the same as 0.5.0. This version was released to check automatic updates.

- The bundled THIRD-PARTY-NOTICES.txt now lists WPF (the UI framework included with .NET)
- The same file now points to docs/development.md for the changes made to Carla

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
