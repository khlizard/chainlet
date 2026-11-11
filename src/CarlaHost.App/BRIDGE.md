# C# ⇔ Web UI ブリッジ仕様

WebView2 の `postMessage` で JSON をやりとりする。C# 側は `CoreWebView2.WebMessageReceived` / `PostWebMessageAsJson`、JS 側は `window.chrome.webview.postMessage` / `addEventListener('message')`。

## リクエスト（JS → C#）

```json
{ "id": 12, "cmd": "setParameter", "args": { "pluginId": 0, "paramId": 3, "value": 0.5 } }
```

## 応答（C# → JS）

```json
{ "type": "reply", "id": 12, "ok": true, "result": { } }
{ "type": "reply", "id": 12, "ok": false, "error": "メッセージ" }
```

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
  clientName: string;        // OSC アドレスの先頭（既定 "Carla"）
  osc: { enabled: boolean; tcpPort: number; udpPort: number; urlTcp: string | null; urlUdp: string | null };
  projectPath: string | null;
  lastError: string | null;
  inputChannels: number;     // デバイスの音声入力チャンネル数（停止中は 0）
  outputChannels: number;    // デバイスの音声出力チャンネル数（停止中は 0）
  inputChannelNames: string[];  // ドライバ（ASIO）が返すチャンネル名。チャンネル 1.. の順。取れないものは ""（ASIO 以外はすべて ""。停止中は空配列）
  outputChannelNames: string[];
  starting: boolean;         // 起動直後、エンジンの起動を待っている間だけ true（起動が終わると engineState イベントで false が届く）
};

type InterfaceInfo = {       // TotalMix FX 連携（OSC, Global OSC モード）
  enabled: boolean; host: string; sendPort: number; receivePort: number;  // sendPort = TotalMix の Port incoming、receivePort = Port outgoing
  status: "off" | "waiting" | "connected" | "error";  // waiting = 5 秒以上 TotalMix から何も届いていない
  error: string | null;      // status が error のときの理由（受信ポートが使用中など）
  device: string | null;     // 例 "Fireface UCX II (1)"
  inputs: string[];          // TotalMix の入力チャンネル名（0 始まり = チャンネル 1..）。ASIO の入力に対応
  playbacks: string[];       // TotalMix の再生（Playback）チャンネル名。ASIO の出力に対応
};

type Settings = {            // %APPDATA%\Chainlet\settings.json
  driver: string; device: string; sampleRate: number | null; bufferSize: number | null;
  oscEnabled: boolean; oscTcpPort: number; oscUdpPort: number;   // 既定 true / 22752 / 22752
  clientName: string;        // 既定 "Carla"
  pluginFolders: string[];   // プラグイン一覧を作るフォルダ
  lastProject: string | null;
  inputLeft: number; inputRight: number; outputLeft: number; outputRight: number;   // ラックの入出力につなぐデバイスのチャンネル（1 始まり、0 = なし）。既定 1 / 2 / 1 / 2
  totalMix: { enabled: boolean; host: string; sendPort: number; receivePort: number };  // 既定 false / "127.0.0.1" / 27004 / 29004
  theme: "auto" | "light" | "dark";   // 既定 "auto"（Windows の設定に従う）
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

| cmd | args | result |
|---|---|---|
| `getState` | — | `{ engine: EngineState, settings: Settings, plugins: Plugin[], interfaceInfo: InterfaceInfo }` |
| `getInterfaceInfo` | — | `InterfaceInfo` |
| `setTotalMix` | `{ enabled, host, sendPort, receivePort }`（ポートは 1〜65535） | `InterfaceInfo`（保存してつなぎ直し、`/sendall` を送って最初の応答を最大 1.5 秒待つ） |
| `setTheme` | `{ theme }`（"auto" / "light" / "dark"。それ以外はエラー） | `Settings`（保存し、ページの配色（`prefers-color-scheme`）とタイトルバーをその場で切り替える） |
| `listDrivers` | — | `Driver[]`（ASIO で動作中は、ASIO のデバイス一覧に起動前に読んだ値を返す） |
| `getDeviceInfo` | `{ driverIndex, device }` | `DeviceInfo \| null`（ASIO で動作中の ASIO デバイスは、起動前に読んだ値。読んでいないデバイスは `null`） |
| `applyAudioSettings` | `{ driver, device, sampleRate, bufferSize, oscEnabled, oscTcpPort, oscUdpPort, clientName }` | `EngineState`（エンジンを再起動。プラグイン構成は保持する） |
| `setAudioRouting` | `{ inputLeft, inputRight, outputLeft, outputRight }`（0 以上の整数。負数はエラー） | `Settings`（保存し、エンジンを再起動せずその場でつなぎ直す。エンジン起動・プロジェクト読み込みのたびに自動で再適用する） |
| `listPluginFiles` | — | `PluginFile[]`（`settings.pluginFolders` を走査。VST3 は中のプラグインを列挙するため別プロセスで開き、1 ファイルが複数項目になる。結果は `%LOCALAPPDATA%\Chainlet\vst3-classes.json` にキャッシュ。VST2 / CLAP は読み込まない。VST3 が読み取れたプラグインと名前が同じ VST2 は含めない） |
| `setPluginFolders` | `{ folders: string[] }` | `Settings` |
| `browseFolder` | — | `string \| null`（フォルダ選択ダイアログ） |
| `addPlugin` | `{ path, type, label? }` | `Plugin[]` |
| `addPluginFromDialog` | — | `Plugin[] \| null`（ファイル選択ダイアログ。キャンセル時 null） |
| `removePlugin` | `{ pluginId }` | `Plugin[]` |
| `movePlugin` | `{ pluginId, toIndex }` | `Plugin[]`（並べ替え。Carla の `carla_switch_plugins` を使う） |
| `setParameter` | `{ pluginId, paramId, value }` | `{ text: string }` |
| `setActive` | `{ pluginId, active }` | —（`false` はバイパス。入力をそのまま次のプラグインへ流す） |
| `setVolume` | `{ pluginId, value }` | — |
| `setDryWet` | `{ pluginId, value }` | — |
| `showPluginUi` | `{ pluginId, show }` | — |
| `saveProject` | `{ saveAs: boolean }` | `string \| null`（保存先。saveAs か未保存ならダイアログ） |
| `openProject` | — | `{ engine, plugins } \| null`（ダイアログ） |
| `newProject` | — | `Plugin[]`（全プラグイン削除） |

## イベント

| name | data | いつ |
|---|---|---|
| `engineState` | `EngineState` | 起動・停止・設定変更・エラー |
| `pluginsChanged` | `Plugin[]` | 追加・削除・並べ替え・プロジェクト読み込み（OSC 経由の追加・削除も含む） |
| `parameterChanged` | `{ pluginId, paramId, value, text }` | 値の変化（OSC・プラグイン画面からの変更を含む） |
| `pluginStateChanged` | `{ pluginId, active, volume, dryWet, uiVisible }` | 有効・音量・Dry/Wet・画面表示の変化 |
| `error` | `{ message }` | エンジンからのエラー |
| `levels` | `{ rack: [inL, inR, outL, outR], plugins: [outL, outR][] }` | 音量ゲージ用のピーク値。線形 0〜1（1.0 で頭打ち）、前回送ってからの最大値。動作中に約 25 回/秒。`plugins` はラックの順。無音が続く間は 0 を 1 回送ったあと送らない |
| `interfaceInfo` | `InterfaceInfo` | TotalMix からの名前の変化・接続状態の変化（200ms 以上の間隔でまとめて送る） |

## OSC アドレス（UI の表示用）

`/<clientName>/<pluginId>/<method> <args>`。主なもの：

- `set_parameter_value i f`（パラメータ番号、実値。正規化値ではない）
- `set_active i`（0 = バイパス / 1 = 有効）、`set_volume f`、`set_drywet f`
- `note_on i i i`（チャンネル、ノート、ベロシティ）、`note_off i i`
