import { request } from "./bridge.js";
import { h, $, baseName, latencyMs } from "./dom.js";
import { store, on, select, setPlugins, setEngine, clearError, showError } from "./store.js";
import { run } from "./actions.js";
import { openAudio } from "./audio.js";

let lastShownEngineError = null;
let confirmNew = false;
let busy = false;

function sep() {
  return h("span", { class: "sep", "aria-hidden": "true" }, "·");
}

function renderStatus() {
  const e = store.engine;
  const box = $("#engine-status");
  box.replaceChildren();
  if (!e) {
    box.append(h("span", { class: "run-state" }, "起動中"));
    return;
  }
  const lat = latencyMs(e);
  const device = e.device || "既定デバイス";
  const parts = [
    h("span", { class: "run-state" }, e.starting ? "起動中" : e.running ? "動作中" : "停止中"),
    h("span", null, e.driver || "ドライバ未設定"),
    h("span", null, device),
  ];
  if (e.running) {
    parts.push(
      h("span", { class: "num" }, `${e.sampleRate} Hz`),
      h("span", { class: "num" }, `${e.bufferSize} samples`),
      h("span", { class: "num" }, lat == null ? "" : `${lat.toFixed(1)} ms`),
    );
  }
  parts.forEach((p, i) => {
    if (i) box.append(sep());
    box.append(p);
  });

  // 起動に失敗したときは理由をエラーバーに出す（同じ内容は繰り返し出さない）
  if (!e.running && e.lastError && e.lastError !== lastShownEngineError) {
    lastShownEngineError = e.lastError;
    showError(`エンジンを起動できません: ${e.lastError}（オーディオ設定を確認してください）`);
  }
  if (e.running) lastShownEngineError = null;

  const osc = $("#osc-status");
  const text = e.osc?.enabled ? `OSC UDP ${e.osc.udpPort}` : "OSC 無効";
  osc.textContent = text;
  osc.setAttribute("aria-label", `${text}、OSC の情報を表示`);

  $("#project-name").textContent = e.projectPath ? `プロジェクト: ${baseName(e.projectPath)}` : "";
}

function actionButton(label, fn, extra = {}) {
  return h("button", { type: "button", class: "btn", disabled: busy, onclick: fn, ...extra }, label);
}

function renderActions() {
  const box = $("#topbar-actions");
  box.replaceChildren();
  if (confirmNew) {
    box.append(h("span", { class: "confirm-inline" },
      h("span", null, "全プラグインを削除して新規にします。"),
      actionButton("新規にする", doNew, { class: "btn btn-danger", "data-fk": "new-go" }),
      actionButton("キャンセル", () => { confirmNew = false; renderActions(); }),
    ));
  } else {
    box.append(actionButton("新規", () => {
      if (store.plugins.length === 0) return doNew();
      confirmNew = true;
      renderActions();
      $('[data-fk="new-go"]')?.focus();
    }));
  }
  box.append(
    actionButton("開く", doOpen),
    actionButton("保存", () => doSave(false)),
    actionButton("名前を付けて保存", () => doSave(true)),
    actionButton("オーディオ設定", () => openAudio()),
  );
}

async function guarded(fn) {
  busy = true;
  renderActions();
  await run(fn);
  busy = false;
  confirmNew = false;
  renderActions();
}

function doNew() {
  return guarded(async () => {
    const list = await request("newProject");
    store.selectedId = null;
    setPlugins(list);
    setEngine({ ...store.engine, projectPath: null });
  });
}

function doOpen() {
  return guarded(async () => {
    const r = await request("openProject");
    if (!r) return;
    store.selectedId = null;
    if (r.settings) store.settings = r.settings; // .chainlet は音と OSC の設定も入れ替える
    if (r.engine) setEngine(r.engine);
    setPlugins(r.plugins);
  });
}

function doSave(saveAs) {
  return guarded(async () => {
    const path = await request("saveProject", { saveAs });
    if (path) setEngine({ ...store.engine, projectPath: path });
  });
}

export function initTopbar() {
  on("engine", renderStatus);
  $("#osc-status").addEventListener("click", () => select(null));
  $("#error-close").addEventListener("click", clearError);
  on("error", () => {
    const bar = $("#error-bar");
    bar.hidden = !store.error;
    $("#error-text").textContent = store.error || "";
  });
  renderActions();
  renderStatus();
}
