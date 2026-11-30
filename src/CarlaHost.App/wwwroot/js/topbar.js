import { h, $, baseName, latencyMs, focusKey } from "./dom.js";
import { meterEl } from "./meters.js";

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

  function renderStatus(e) {
    const key = JSON.stringify([e?.starting, e?.running, e?.driver, e?.device, e?.sampleRate, e?.bufferSize]);
    if (key === lastStatusKey) return;
    lastStatusKey = key;
    status.replaceChildren();
    if (!e) {
      status.append(h("span", { class: "run-state" }, "起動中"));
      return;
    }
    const lat = latencyMs(e);
    const parts = [
      h("span", { class: "run-state" }, e.starting ? "起動中" : e.running ? "動作中" : "停止中"),
      h("span", null, e.driver || "ドライバ未設定"),
      h("span", null, e.device || "既定デバイス"),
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
    for (const [target, key, label] of [["input", "inputActive", "入力"], ["output", "outputActive", "出力"]]) {
      const btn = io[target];
      const active = e?.[key] !== false;
      btn.disabled = !e?.running || busy;
      btn.textContent = active ? "ON" : "OFF";
      btn.setAttribute("aria-checked", active ? "true" : "false");
      btn.setAttribute("aria-label", `${label} ${active ? "ON" : "OFF（無音）"}`);
    }
  }

  function renderRuntime(e, r) {
    runtimeBox.hidden = !e?.running || !r;
    if (runtimeBox.hidden) return;
    loadText.textContent = `負荷 ${r.load}%`;
    xrunBtn.textContent = `音切れ ${r.xruns} 回`;
    xrunBtn.setAttribute("aria-label", `音切れ ${r.xruns} 回。押すと 0 に戻す`);
    xrunBtn.disabled = r.xruns === 0;
  }

  function renderActions(busy, discard, focus) {
    const key = `${busy}|${discard}`;
    if (key !== lastActionsKey) {
      lastActionsKey = key;
      actions.replaceChildren();
      if (discard) {
        const isNew = discard === "new";
        actions.append(h("span", { class: "confirm-inline" },
          h("span", { id: "discard-q" }, isNew ? "未保存の変更を捨てて、新規にします。" : "未保存の変更を捨てて、別のプロジェクトを開きます。"),
          h("button", {
            type: "button", class: "btn btn-danger", disabled: busy, "data-fk": "discard-go", "aria-describedby": "discard-q",
            onclick: () => dispatch({ type: "confirmDiscard" }),
          }, isNew ? "捨てて新規にする" : "捨てて開く"),
          h("button", { type: "button", class: "btn", disabled: busy, onclick: () => dispatch({ type: "cancelConfirm" }) }, "キャンセル"),
        ));
      } else {
        // ほかの操作はメインメニュー。よく使う保存だけここに置く
        actions.append(h("button", { type: "button", class: "btn", disabled: busy, onclick: () => dispatch({ type: "file", name: "save" }) }, "保存"));
      }
    }
    focusKey(actions, focus);
  }

  return {
    render({ engine: e, runtime, error, busy, discard, focus }) {
      renderStatus(e);
      renderIo(e, busy);
      renderRuntime(e, runtime);
      renderActions(busy, discard, focus);

      const osc = $("#osc-status");
      const text = e?.osc?.enabled ? `OSC UDP ${e.osc.udpPort}` : "OSC 無効";
      osc.textContent = text;
      osc.setAttribute("aria-label", `${text}、OSC の情報を表示`);

      const name = e?.projectPath ? `プロジェクト: ${baseName(e.projectPath)}` : "";
      $("#project-name").textContent = e?.modified ? `${name}（未保存の変更あり）` : name;

      $("#error-bar").hidden = !error;
      $("#error-text").textContent = error || "";
    },
  };
}
