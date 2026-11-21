import { request } from "./bridge.js";
import { h, $, baseName, latencyMs } from "./dom.js";
import { store, on, select, setPlugins, setEngine, clearError, showError } from "./store.js";
import { run } from "./actions.js";

let lastShownEngineError = null;
let confirming = null; // 未保存の変更を捨てる確認を出している操作（"new" / "open"）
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

  const name = e.projectPath ? `プロジェクト: ${baseName(e.projectPath)}` : "";
  $("#project-name").textContent = e.modified ? `${name}（未保存の変更あり）` : name;

  renderIoToggles();
  renderRuntime();
}

// 入力・出力の ON/OFF（OFF は無音）。OSC で切り替えられたときも engineState で届く
function renderIoToggles() {
  const e = store.engine;
  for (const [id, key, label] of [["#in-active", "inputActive", "入力"], ["#out-active", "outputActive", "出力"]]) {
    const btn = $(id);
    const active = e?.[key] !== false;
    btn.disabled = !e?.running;
    btn.textContent = active ? "ON" : "OFF";
    btn.setAttribute("aria-checked", active ? "true" : "false");
    btn.setAttribute("aria-label", `${label} ${active ? "ON" : "OFF（無音）"}`);
  }
}

function toggleIo(target, key) {
  return run(async () => {
    const active = store.engine?.[key] === false;
    await request("setRackActive", { target, active });
    setEngine({ ...store.engine, [key]: active });
  });
}

// 処理負荷と音切れの回数（runtime イベントで約 1 秒ごとに届く）
function renderRuntime() {
  const box = $("#runtime-status");
  box.replaceChildren();
  const r = store.runtime;
  if (!store.engine?.running || !r) return;
  box.append(
    h("span", { class: "num" }, `負荷 ${r.load}%`),
    sep(),
    h("button", {
      type: "button", class: "btn", "aria-label": `音切れ ${r.xruns} 回。押すと 0 に戻す`, disabled: r.xruns === 0,
      onclick: () => run(async () => {
        await request("clearXruns");
        store.runtime = { ...store.runtime, xruns: 0 };
        renderRuntime();
      }),
    }, `音切れ ${r.xruns} 回`),
  );
}

function actionButton(label, fn, extra = {}) {
  return h("button", { type: "button", class: "btn", disabled: busy, onclick: fn, ...extra }, label);
}

// 未保存の変更があるときだけ、捨ててよいかを確かめてから実行する
function guardUnsaved(kind, fn) {
  if (!store.engine?.modified) return fn();
  confirming = kind;
  renderActions();
  $('[data-fk="discard-go"]')?.focus();
}

function renderActions() {
  const box = $("#topbar-actions");
  box.replaceChildren();
  if (confirming) {
    const isNew = confirming === "new";
    box.append(h("span", { class: "confirm-inline" },
      h("span", null, isNew ? "未保存の変更を捨てて、新規にします。" : "未保存の変更を捨てて、別のプロジェクトを開きます。"),
      actionButton(isNew ? "捨てて新規にする" : "捨てて開く", isNew ? doNew : doOpen, { class: "btn btn-danger", "data-fk": "discard-go" }),
      actionButton("キャンセル", () => { confirming = null; renderActions(); }),
    ));
    return;
  }
  // ほかの操作はメインメニュー（menu.js）。よく使う保存だけここに置く
  box.append(actionButton("保存", () => doSave(false)));
}

// メインメニューとショートカットから呼ぶ操作
export const fileCommands = {
  isBusy: () => busy,
  newProject: () => guardUnsaved("new", doNew),
  openProject: () => guardUnsaved("open", doOpen),
  save: () => doSave(false),
  saveAs: () => doSave(true),
};

async function guarded(fn) {
  busy = true;
  confirming = null;
  renderActions();
  await run(fn);
  busy = false;
  renderActions();
}

function doNew() {
  return guarded(async () => {
    const list = await request("newProject");
    store.selectedId = null;
    setPlugins(list);
    setEngine({ ...store.engine, projectPath: null, modified: false });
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
    if (path) setEngine({ ...store.engine, projectPath: path, modified: false });
  });
}

export function initTopbar() {
  on("engine", renderStatus);
  on("runtime", renderRuntime);
  $("#osc-status").addEventListener("click", () => select(null));
  $("#in-active").addEventListener("click", () => toggleIo("input", "inputActive"));
  $("#out-active").addEventListener("click", () => toggleIo("output", "outputActive"));
  $("#error-close").addEventListener("click", clearError);
  on("error", () => {
    const bar = $("#error-bar");
    bar.hidden = !store.error;
    $("#error-text").textContent = store.error || "";
  });
  renderActions();
  renderStatus();
}
