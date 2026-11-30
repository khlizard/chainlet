// C# ホストとの JSON メッセージ（BRIDGE.md）。WebView2 が無い環境では mock.js を使う。
const TIMEOUT_MS = 30000;
// タイムアウトさせない要求。ダイアログで選ぶのを待つもの、プラグインやドライバを読むもの（30 秒を超えることがある）。
// 固まったときはホスト側の LoadGuard が「待つ／起動し直す」を聞くので、画面が先に諦めない
const NO_TIMEOUT = new Set([
  "openProject", "saveProject", "browseFolder", "addPluginFromDialog",
  "listPluginFiles", "addPlugin", "applyAudioSettings", "getDeviceInfo", "listDrivers", "showPluginUi", "newProject",
]);
const pending = new Map();
const handlers = new Map();
let nextId = 1;
let send;

export function on(name, handler) {
  if (!handlers.has(name)) handlers.set(name, []);
  handlers.get(name).push(handler);
}

function dispatch(name, data) {
  for (const fn of handlers.get(name) || []) {
    try {
      fn(data);
    } catch (e) {
      console.error(e);
    }
  }
}

function handleMessage(msg) {
  if (typeof msg === "string") {
    try {
      msg = JSON.parse(msg);
    } catch {
      return;
    }
  }
  if (!msg || typeof msg !== "object") return;
  if (msg.type === "reply") {
    const p = pending.get(msg.id);
    if (!p) return;
    pending.delete(msg.id);
    clearTimeout(p.timer);
    if (msg.ok) p.resolve(msg.result);
    else p.reject(new Error(msg.error || "不明なエラー"));
  } else if (msg.type === "event") {
    dispatch(msg.name, msg.data);
  }
}

export const isMock = !window.chrome?.webview;

if (!isMock) {
  window.chrome.webview.addEventListener("message", (e) => handleMessage(e.data));
  send = (msg) => window.chrome.webview.postMessage(msg);
} else {
  const { createMock } = await import("./mock.js");
  const mock = createMock(dispatch);
  send = (msg) => {
    mock.handle(msg).then((reply) => setTimeout(() => handleMessage(reply), 40));
  };
}

export function request(cmd, args) {
  return new Promise((resolve, reject) => {
    const id = nextId++;
    const timer = NO_TIMEOUT.has(cmd) ? undefined : setTimeout(() => {
      pending.delete(id);
      reject(new Error(`${cmd}: 応答がありません（30 秒でタイムアウト）`));
    }, TIMEOUT_MS);
    pending.set(id, { resolve, reject, timer });
    send({ id, cmd, args: args ?? {} });
  });
}
