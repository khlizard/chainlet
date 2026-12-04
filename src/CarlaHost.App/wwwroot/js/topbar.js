import { h, $, baseName, latencyMs, focusKey } from "./dom.js";
import { meterEl } from "./meters.js";
import { t, tn } from "./i18n.js";

// 上の帯：エンジンの状態、入力・出力の ON/OFF、負荷と音切れ、OSC、プロジェクト名、保存、エラーバー。
// 受け身のビュー。props で描き、押された操作は dispatch に渡すだけ

function sep() {
  return h("span", { class: "sep", "aria-hidden": "true" }, "·");
}

export function mountTopbar(dispatch) {
  const status = $("#engine-status");
  const runtimeBox = $("#runtime-status");
  const actions = $("#topbar-actions");
  const io = { input: $("#in-active"), output: $("#out-active") };
  io.input.after(meterEl("in"));
  io.output.after(meterEl("out"));

  // 負荷と音切れは約 1 秒ごとに変わる。作り直すとフォーカスとクリックが消えるので、要素は 1 回だけ作る
  const loadText = h("span", { class: "num" });
  const xrunBtn = h("button", { type: "button", class: "btn", onclick: () => dispatch({ type: "clearXruns" }) });
  runtimeBox.append(loadText, sep(), xrunBtn);

  $("#osc-status").addEventListener("click", () => dispatch({ type: "showOsc" }));
  io.input.addEventListener("click", () => dispatch({ type: "toggleIo", target: "input" }));
  io.output.addEventListener("click", () => dispatch({ type: "toggleIo", target: "output" }));
  $("#error-close").addEventListener("click", () => dispatch({ type: "dismissError" }));

  let lastStatusKey = "";
  let lastActionsKey = "";

  function renderStatus(e, lang) {
    const key = JSON.stringify([lang, e?.starting, e?.running, e?.driver, e?.device, e?.sampleRate, e?.bufferSize]);
    if (key === lastStatusKey) return;
    lastStatusKey = key;
    status.replaceChildren();
    if (!e) {
      status.append(h("span", { class: "run-state" }, t("engine.starting")));
      return;
    }
    const lat = latencyMs(e);
    const parts = [
      h("span", { class: "run-state" }, e.starting ? t("engine.starting") : e.running ? t("engine.running") : t("engine.stopped")),
      h("span", null, e.driver || t("engine.noDriver")),
      h("span", null, e.device || t("engine.defaultDevice")),
    ];
    if (e.running) {
      parts.push(
        h("span", { class: "num" }, `${e.sampleRate} Hz`),
        h("span", { class: "num" }, `${e.bufferSize} samples`),
        h("span", { class: "num" }, lat == null ? "" : `${lat.toFixed(1)} ms`),
      );
    }
    parts.forEach((p, i) => {
      if (i) status.append(sep());
      status.append(p);
    });
  }

  function renderIo(e, busy) {
    for (const [target, key, label] of [["input", "inputActive", t("topbar.input")], ["output", "outputActive", t("topbar.output")]]) {
      const btn = io[target];
      const active = e?.[key] !== false;
      btn.disabled = !e?.running || busy;
      btn.textContent = active ? "ON" : "OFF";
      btn.setAttribute("aria-checked", active ? "true" : "false");
      btn.setAttribute("aria-label", active ? t("topbar.ioOnAria", { name: label }) : t("topbar.ioOffAria", { name: label }));
    }
  }

  function renderRuntime(e, r) {
    runtimeBox.hidden = !e?.running || !r;
    if (runtimeBox.hidden) return;
    loadText.textContent = t("topbar.load", { load: r.load });
    xrunBtn.textContent = tn("topbar.xruns", r.xruns);
    xrunBtn.setAttribute("aria-label", tn("topbar.xrunsAria", r.xruns));
    xrunBtn.disabled = r.xruns === 0;
  }

  function renderActions(busy, discard, focus, lang) {
    const key = `${busy}|${discard}|${lang}`;
    if (key !== lastActionsKey) {
      lastActionsKey = key;
      actions.replaceChildren();
      if (discard) {
        const isNew = discard === "new";
        actions.append(h("span", { class: "confirm-inline" },
          h("span", { id: "discard-q" }, isNew ? t("topbar.discardNewQ") : t("topbar.discardOpenQ")),
          h("button", {
            type: "button", class: "btn btn-danger", disabled: busy, "data-fk": "discard-go", "aria-describedby": "discard-q",
            onclick: () => dispatch({ type: "confirmDiscard" }),
          }, isNew ? t("topbar.discardNew") : t("topbar.discardOpen")),
          h("button", { type: "button", class: "btn", disabled: busy, onclick: () => dispatch({ type: "cancelConfirm" }) }, t("common.cancel")),
        ));
      } else {
        // ほかの操作はメインメニュー。よく使う保存だけここに置く
        actions.append(h("button", { type: "button", class: "btn", disabled: busy, onclick: () => dispatch({ type: "file", name: "save" }) }, t("menu.save")));
      }
    }
    focusKey(actions, focus);
  }

  return {
    render({ engine: e, runtime, error, busy, discard, focus, lang }) {
      renderStatus(e, lang);
      renderIo(e, busy);
      renderRuntime(e, runtime);
      renderActions(busy, discard, focus, lang);

      const osc = $("#osc-status");
      const text = e?.osc?.enabled ? `OSC UDP ${e.osc.udpPort}` : t("topbar.oscOff");
      osc.textContent = text;
      osc.setAttribute("aria-label", t("topbar.oscAria", { status: text }));

      const name = e?.projectPath ? t("topbar.project", { name: baseName(e.projectPath) }) : "";
      $("#project-name").textContent = e?.modified ? t("topbar.projectModified", { name }) : name;

      $("#error-bar").hidden = !error;
      $("#error-text").textContent = error || "";
    },
  };
}
