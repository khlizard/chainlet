# C# ⇔ Web UI ブリッジ仕様

WebView2 の `postMessage` で JSON をやりとりする。C# 側は `CoreWebView2.WebMessageReceived` / `PostWebMessageAsJson`、JS 側は `window.chrome.webview.postMessage` / `addEventListener('message')`。

## 開始 URL と言語

C# は起動時に言語（`ja` / `en`）を決め、開始 URL の `?lang=` で渡す（例 `https://carlahost.example/index.html?lang=en`）。JS はその言語の文言（`i18n/<言語>.json`）を読んでからビューを取り付ける。言語を切り替えたあとは `setLanguage` の結果の `language` を使う。

画面と C# の文言は `wwwroot/i18n/<言語>.json` に置き、両方が同じファイルを読む（C# は `Strings`、JS は `js/i18n.js`）。

## リクエスト（JS → C#）

```json
{ "id": 12, "cmd": "setParameter", "args": { "pluginId": 0, "paramId": 3, "value": 0.5 } }
```

JS 側は、30 秒たっても応答が無ければ失敗として扱う（`bridge.js` の `TIMEOUT_MS`）。ただし次の要求はタイムアウトさせない（`NO_TIMEOUT`）。ダイアログで選ぶのを待つもの、プラグインやドライバを読むもので、30 秒を超えることがあるため。固まったときは C# 側の LoadGuard が「待つ／起動し直す」を聞く。

- `openProject`、`saveProject`、`browseFolder`、`addPluginFromDialog`
- `listPluginFiles`、`addPlugin`、`applyAudioSettings`、`getDeviceInfo`、`listDrivers`、`showPluginUi`、`newProject`
- `setMenu`（ファイル選択などのダイアログを出している間は、C# が受け取れないため）

## 応答（C# → JS）

```json
{ "type": "reply", "id": 12, "ok": true, "result": { } }
{ "type": "reply", "id": 12, "ok": false, "error": "メッセージ" }
```

引数が無い・型が違う・範囲外のときもエラーになる。想定外の失敗は詳細を返さず「予期しないエラー…」とだけ返し、詳細はログに書く。

エラーの文（`error`、`EngineState.lastError`、`error` イベントの `message`）は、その時点の言語で C# が作る。言語を切り替える前に作られた文は、前の言語のまま残る。Carla やドライバが返す文は訳さない。

## イベント（C# → JS、要求なしで送られる）

```json
{ "type": "event", "name": "parameterChanged", "data": { "pluginId": 0, "paramId": 3, "value": 0.5 } }
```

## 型

```ts
type EngineState = {
  running: boolean;
  driver: string;            // 例 "WASAPI"
  device: string;            // 空文字 = 既定デバイス
  sampleRate: number;        // 実際の値（停止中は 0）
  bufferSize: number;        // 実際の値（停止中は 0）
  clientName: string;        // OSC アドレスの先頭（既定 "Chainlet"）
  osc: { enabled: boolean; tcpPort: number; udpPort: number; urlTcp: string | null; urlUdp: string | null };
  projectPath: string | null;
  modified: boolean;         // 保存していない変更があるか（OSC で届いた変更は数えない）
  inputActive: boolean; outputActive: boolean;   // ラックの入力・出力の ON/OFF（OFF は無音）。保存されず、起動のたびに true
  lastError: string | null;
  inputChannels: number;     // デバイスの音声入力チャンネル数（停止中は 0）
  outputChannels: number;    // デバイスの音声出力チャンネル数（停止中は 0）
  inputChannelNames: string[];  // ドライバ（ASIO）が返すチャンネル名。チャンネル 1.. の順。取れないものは ""（ASIO 以外はすべて ""。停止中は空配列）
  outputChannelNames: string[];
  starting: boolean;         // 起動直後、エンジンの起動を待っている間だけ true（起動が終わると engineState イベントで false が届く）
};

type Settings = {            // %APPDATA%\Chainlet\settings.json
  driver: string; device: string; sampleRate: number | null; bufferSize: number | null;
  oscEnabled: boolean; oscTcpPort: number; oscUdpPort: number;   // 既定 true / 22752 / 22752
  oscAllowRemote: boolean;   // 他の機器からの OSC も受け付けるか。既定 false（この PC からだけ）。プロジェクトには入らない
  clientName: string;        // 既定 "Chainlet"
  pluginFolders: string[];   // プラグイン一覧を作るフォルダ
  lastProject: string | null;
  inputLeft: number; inputRight: number; outputLeft: number; outputRight: number;   // ラックの入出力につなぐデバイスのチャンネル（1 始まり、0 = なし）。既定 1 / 2 / 1 / 2
  theme: "auto" | "light" | "dark";   // 既定 "auto"（Windows の設定に従う）
  language: "auto" | "ja" | "en";     // 既定 "auto"（Windows の表示言語。対応していない言語なら en）。プロジェクトには入らない
  checkForUpdates: boolean;  // 起動時に GitHub Releases で新しい版を探すか。既定 true。画面に項目は無い。プロジェクトには入らない
};

type Parameter = {
  id: number; name: string; unit: string; text: string;   // text = 表示用の値（例 "-6.0 dB"）
  value: number; min: number; max: number; def: number; step: number;
  isBoolean: boolean; isInteger: boolean; isAutomatable: boolean;
};

type Plugin = {
  id: number;                // ラック上の位置（0 から。削除で詰められる）
  name: string; label: string; maker: string;
  type: "VST2" | "VST3" | "CLAP" | "LV2" | "Internal" | string;
  filename: string;
  hasCustomUi: boolean; uiVisible: boolean;
  active: boolean; volume: number; dryWet: number;   // volume 0〜1.27, dryWet 0〜1
  parameters: Parameter[];   // 入力パラメータで有効なもののみ
};

type Driver = { index: number; name: string; devices: string[] };
type DeviceInfo = { bufferSizes: number[]; sampleRates: number[] };
type PluginFile = {
  path: string; name: string; type: "VST2" | "VST3" | "CLAP"; folder: string;
  label?: string | null;   // VST3 のクラス ID（"0x…,0x…,0x…,0x…"）。null ならファイル内の最初のプラグイン
  vendor?: string | null;
};
```

## コマンド

起動の途中（前回の終了への対応を聞くダイアログを出している間など、`EngineState.starting` が true の間）は、`applyAudioSettings`・`setAudioRouting`・`openProject`・`saveProject` をエラー（「起動中です」）で断る。エンジンが動いていない間は、プラグインを扱うコマンドもエラーになる。

| cmd | args | result |
|---|---|---|
| `getState` | — | `{ engine: EngineState, settings: Settings, plugins: Plugin[], app: { version, sourceUrl }, update: { version } | null }`（`app` は「このアプリについて」の表示用。`update` はダウンロードを終えた新しい版） |
| `applyUpdate` | — | `null`（ダウンロード済みの新しい版を入れて起動し直す。ホストはこのあとウィンドウを閉じる。未保存の変更の確認はしないので、画面が先に聞く。準備のできた版が無ければエラー） |
| `openDocument` | `{ name: "license" \| "notices" }` | `null`（同梱の `LICENSE.txt` / `THIRD-PARTY-NOTICES.txt` を既定のアプリで開く） |
| `openLink` | `{ name: "site" \| "repository" \| "x" \| "booth" }` | `null`（制作者のサイトなどを既定のブラウザで開く。URL は C# 側に決め打ち。ほかの名前はエラー） |
| `setTheme` | `{ theme }`（"auto" / "light" / "dark"。それ以外はエラー） | `Settings`（保存し、ページの配色（`prefers-color-scheme`）とタイトルバーをその場で切り替える） |
| `setLanguage` | `{ language }`（"auto" / "ja" / "en"。それ以外はエラー） | `{ settings: Settings, language: "ja" \| "en" }`（保存し、C# の文言をその場で切り替える。`language` は "auto" を解決した実際の言語。ブラウザの入力欄の検証の文は WebView2 の起動時の言語のままで、次の起動から変わる） |
| `setMenu` | `{ canOperate: boolean, canAbout: boolean, theme, language }` | `null`（メインメニュー（`MainMenu.cs`）の状態。`canOperate` はファイル操作とオーディオ設定、`canAbout` は「このアプリについて」を選べるか。`theme`・`language` は選択中の値（設定の値。"auto" を含む）。受け取るたびに、文言も今の言語に直す。画面は変わったときだけ送る。最初に届くまで選べるのは「終了」だけ） |
| `setRackActive` | `{ target: "input" \| "output", active: boolean }` | `null`（ラックの入力または出力を ON/OFF。OSC で変わったときは `engineState` で届く） |
| `clearXruns` | — | `null`（音切れの回数を 0 に戻す） |
| `listDrivers` | — | `Driver[]`（ASIO で動作中は、ASIO のデバイス一覧に起動前に読んだ値を返す） |
| `getDeviceInfo` | `{ driverIndex, device }`（`driverIndex` が一覧の範囲外ならエラー） | `DeviceInfo \| null`（ASIO で動作中の ASIO デバイスは、起動前に読んだ値。読んでいないデバイスは `null`） |
| `applyAudioSettings` | `{ driver, device, sampleRate, bufferSize, oscEnabled, oscTcpPort, oscUdpPort, oscAllowRemote, clientName }`（`sampleRate` は 22050〜384000、`bufferSize` は 8〜8192、どちらも null は既定。ポートは 0〜65535（0 は空いている番号）。`clientName` は半角英数字と `_` `-` で 64 文字まで、空は既定。範囲外はエラー） | `EngineState`（エンジンを再起動。プラグイン構成は保持する。途中で失敗したら設定は元に戻す） |
| `setAudioRouting` | `{ inputLeft, inputRight, outputLeft, outputRight }`（0 以上の整数。負数はエラー） | `Settings`（保存し、エンジンを再起動せずその場でつなぎ直す。エンジン起動・プロジェクト読み込みのたびに自動で再適用する） |
| `listPluginFiles` | — | `PluginFile[]`（`settings.pluginFolders` を走査。VST3 は中のプラグインを列挙するため別プロセスで開き、1 ファイルが複数項目になる。結果は `%LOCALAPPDATA%\Chainlet\vst3-classes.json` にキャッシュ。VST2 / CLAP は読み込まない。VST3 が読み取れたプラグインと名前が同じ VST2 は含めない） |
| `setPluginFolders` | `{ folders: string[] }` | `Settings` |
| `browseFolder` | — | `string \| null`（フォルダ選択ダイアログ） |
| `addPlugin` | `{ path, type, label? }` | `Plugin[]` |
| `addPluginFromDialog` | — | `Plugin[] \| null`（ファイル選択ダイアログ。キャンセル時 null） |
| `removePlugin` | `{ pluginId }` | `Plugin[]` |
| `movePlugin` | `{ pluginId, toIndex }` | `Plugin[]`（並べ替え。Carla の `carla_switch_plugins` を使う） |
| `setParameter` | `{ pluginId, paramId, value }`（`value` が数でなければエラー） | `{ text: string }` |
| `setActive` | `{ pluginId, active }` | —（`false` はバイパス。入力をそのまま次のプラグインへ流す） |
| `setVolume` | `{ pluginId, value }`（0〜1.27 に丸める） | — |
| `setDryWet` | `{ pluginId, value }`（0〜1 に丸める） | — |
| `showPluginUi` | `{ pluginId, show }` | — |
| `saveProject` | `{ saveAs: boolean }` | `string \| null`（保存先。常に `.chainlet`＝ラックと、音・OSC の設定。saveAs、未保存、または `.carxp` を開いているときはダイアログ。エンジンが止まっていても、復元を待っているラックがあればそれを保存する） |
| `openProject` | — | `{ engine, plugins, settings } \| null`（ダイアログ。ラックは入れ替える。`.chainlet` は音・OSC の設定も入れ替え、エンジンの設定が違えば起動し直す。`.carxp` はラックだけ。ラックを読めなかったら保存先は外れる（`projectPath` が null）。読み込めなかったプラグインがあれば `error` で知らせ、未保存の変更ありにする） |
| `newProject` | — | `Plugin[]`（全プラグイン削除） |

## イベント

| name | data | いつ |
|---|---|---|
| `engineState` | `EngineState` | 起動・停止・設定変更・エラー |
| `pluginsChanged` | `Plugin[]` | 追加・削除・並べ替え・プロジェクト読み込み（OSC 経由の追加・削除も含む） |
| `parameterChanged` | `{ pluginId, paramId, value, text }` | 値の変化（OSC・プラグイン画面からの変更を含む） |
| `pluginStateChanged` | `{ pluginId, active, volume, dryWet, uiVisible }` | 有効・音量・Dry/Wet・画面表示の変化 |
| `menu` | `{ command, value }` | メインメニューで項目を選んだとき。`command` は `new` / `open` / `save` / `saveAs` / `audio` / `about` / `theme` / `language`。`value` は `theme`・`language` のときの値で、ほかは null。実行するかは画面が決める（「終了」はホストがウィンドウを閉じ、画面には送らない） |
| `error` | `{ message }` | エンジンからのエラー |
| `levels` | `{ rack: [inL, inR, outL, outR], plugins: [outL, outR][] }` | 音量ゲージ用のピーク値。線形 0〜1（1.0 で頭打ち）、前回送ってからの最大値。動作中に約 25 回/秒。`plugins` はラックの順。無音が続く間は 0 を 1 回送ったあと送らない |
| `updateReady` | `{ version }` | 新しい版のダウンロードを終えたとき（インストールした Chainlet で、起動の約 10 秒後に 1 回だけ探す。`checkForUpdates` が false なら探さない） |
| `runtime` | `{ load: number, xruns: number }` | 処理負荷（%、整数）と音切れの回数。動作中に約 1 秒ごと、変わったときだけ |

## OSC アドレス（UI の表示用）

`/<clientName>/<pluginId>/<method> <args>`。主なもの：

- `set_parameter_value i f`（パラメータ番号、実値。正規化値ではない）
- `set_parameter_value/<パラメータ番号> f`（値を 1 つしか送れない送信側向け。値は `f` / `i` / `T` / `F` のどれでもよい）
- `set_active i`（0 = バイパス / 1 = 有効）、`set_volume f`、`set_drywet f`
- `toggle_active`、`toggle_parameter/<パラメータ番号>`（押すたびに切り替え。パラメータは最小値と最大値の間。引数なしか 0 以外の値で切り替え、0 は無視）
- 数値の引数は、どのメソッドでも `i` / `f` / `T` / `F` のどれで送ってもよい（送信側によって型が違うため）
- `note_on i i i`（チャンネル、ノート、ベロシティ）、`note_off i i`
