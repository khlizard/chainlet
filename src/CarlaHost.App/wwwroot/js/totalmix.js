import { request } from "./bridge.js";
import { $ } from "./dom.js";
import { icon } from "./icons.js";
import { store, on } from "./store.js";

let ready = false;

function statusText(info) {
  if (!info || info.status === "off") return "連携していません。";
  if (info.status === "error") return "";
  if (info.status === "waiting") return "TotalMix FX から応答がありません。TotalMix FX が起動しているか、下の設定が合っているかを確認してください。";
  const n = (list) => (list || []).filter(Boolean).length;
  return `接続中: ${info.device || "TotalMix FX"}（入力 ${n(info.inputs)}・再生 ${n(info.playbacks)} チャンネルの名前を受信）`;
}

function render() {
  const info = store.interfaceInfo;
  $("#tm-status").textContent = statusText(info);
  setError(info?.status === "error" ? info.error || "接続できませんでした" : "");
}

function setError(msg) {
  const el = $("#tm-error");
  el.hidden = !msg;
  el.textContent = msg || "";
}

function syncEnabled() {
  const enabled = $("#tm-enabled").checked;
  for (const id of ["#tm-host", "#tm-send", "#tm-recv"]) $(id).disabled = !enabled;
}

async function apply(ev) {
  ev.preventDefault();
  const enabled = $("#tm-enabled").checked;
  if (enabled && !$("#tm-form").reportValidity()) return;
  const btn = $("#tm-apply");
  btn.disabled = true;
  btn.textContent = "接続中…";
  btn.setAttribute("aria-busy", "true");
  setError("");
  try {
    store.interfaceInfo = await request("setTotalMix", {
      enabled,
      host: $("#tm-host").value.trim() || "127.0.0.1",
      sendPort: Number($("#tm-send").value),
      receivePort: Number($("#tm-recv").value),
    });
    render();
  } catch (e) {
    setError(e.message || String(e));
  }
  btn.disabled = false;
  btn.textContent = "保存して接続";
  btn.removeAttribute("aria-busy");
}

function init() {
  if (ready) return;
  ready = true;
  $("#tm-close").append(icon("x"));
  $("#tm-close").addEventListener("click", () => $("#tm-dialog").close());
  $("#tm-enabled").addEventListener("change", syncEnabled);
  $("#tm-form").addEventListener("submit", apply);
  on("interface", () => { if ($("#tm-dialog").open) render(); });
}

export function openTotalMix() {
  init();
  const info = store.interfaceInfo || {};
  $("#tm-enabled").checked = info.enabled ?? false;
  $("#tm-host").value = info.host || "127.0.0.1";
  $("#tm-send").value = info.sendPort || 27004;
  $("#tm-recv").value = info.receivePort || 29004;
  syncEnabled();
  render();
  $("#tm-dialog").showModal();
}
