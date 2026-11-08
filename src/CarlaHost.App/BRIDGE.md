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
};

type Settings = {            // %APPDATA%\CarlaHostController\settings.json
  driver: string; device: string; sampleRate: number | null; bufferSize: number | null;
  oscEnabled: boolean; oscTcpPort: number; oscUdpPort: number;   // 既定 true / 22752 / 22752
  clientName: string;        // 既定 "Carla"
  pluginFolders: string[];   // プラグイン一覧を作るフォルダ
  lastProject: string | null;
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
type PluginFile = { path: string; name: string; type: "VST2" | "VST3" | "CLAP"; folder: string };
```

## コマンド

| cmd | args | result |
|---|---|---|
| `getState` | — | `{ engine: EngineState, settings: Settings, plugins: Plugin[] }` |
| `listDrivers` | — | `Driver[]` |
| `getDeviceInfo` | `{ driverIndex, device }` | `DeviceInfo \| null` |
| `applyAudioSettings` | `{ driver, device, sampleRate, bufferSize, oscEnabled, oscTcpPort, oscUdpPort, clientName }` | `EngineState`（エンジンを再起動。プラグイン構成は保持する） |
| `listPluginFiles` | — | `PluginFile[]`（`settings.pluginFolders` を走査。DLL は読み込まない） |
| `setPluginFolders` | `{ folders: string[] }` | `Settings` |
| `browseFolder` | — | `string \| null`（フォルダ選択ダイアログ） |
| `addPlugin` | `{ path, type }` | `Plugin[]` |
| `addPluginFromDialog` | — | `Plugin[] \| null`（ファイル選択ダイアログ。キャンセル時 null） |
| `removePlugin` | `{ pluginId }` | `Plugin[]` |
| `movePlugin` | `{ pluginId, toIndex }` | `Plugin[]`（並べ替え。Carla の `carla_switch_plugins` を使う） |
| `setParameter` | `{ pluginId, paramId, value }` | `{ text: string }` |
| `setActive` | `{ pluginId, active }` | — |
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

## OSC アドレス（UI の表示用）

`/<clientName>/<pluginId>/<method> <args>`。主なもの：

- `set_parameter_value i f`（パラメータ番号、実値。正規化値ではない）
- `set_active i`（0/1）、`set_volume f`、`set_drywet f`
- `note_on i i i`（チャンネル、ノート、ベロシティ）、`note_off i i`
