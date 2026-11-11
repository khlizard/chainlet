import { h, $, iconButton, textButton } from "./dom.js";
import { icon } from "./icons.js";
import { store, on, emit, select } from "./store.js";
import { movePlugin, removePlugin, setActive, showUi } from "./actions.js";
import { openAdd } from "./addplugin.js";
import { meterEl } from "./meters.js";

function addButton() {
  return h("button", { type: "button", class: "btn btn-primary", onclick: openAdd }, icon("plus"), "プラグインを追加");
}

function row(p, index, count) {
  const fk = (k) => `${k}:${p.id}`;
  const selected = p.id === store.selectedId;

  const selectBtn = h("button", {
    type: "button", class: "rack-select", "aria-current": selected ? "true" : null, "data-fk": fk("sel"),
    onclick: () => select(p.id),
  },
  h("span", { class: "rack-main" },
    h("span", { class: "rack-index num" }, p.id),
    h("span", { class: "rack-name" }, p.name),
    h("span", { class: "tag" }, p.type),
    p.maker ? h("span", { class: "rack-maker" }, p.maker) : null));

  const actions = h("div", { class: "rack-actions" });
  if (store.confirmRemoveId === p.id) {
    actions.append(
      h("span", null, "このプラグインを削除しますか？"),
      h("button", { type: "button", class: "btn btn-danger", "data-fk": fk("rm-go"), onclick: () => removePlugin(p.id) }, "削除する"),
      textButton("キャンセル", () => { store.confirmRemoveId = null; store.pendingFocus = fk("rm"); emit("pluginState"); }, { "data-fk": fk("rm-cancel") }),
    );
  } else {
    actions.append(
      h("button", {
        type: "button", class: "btn toggle", role: "switch", "aria-checked": p.active ? "true" : "false",
        "aria-label": `${p.name} の有効状態 ${p.active ? "ON" : "OFF"}`, "data-fk": fk("on"),
        onclick: () => setActive(p, !p.active),
      }, p.active ? "ON" : "OFF"),
    );
    if (p.hasCustomUi) {
      actions.append(textButton(p.uiVisible ? "画面を閉じる" : "画面を開く", () => showUi(p, !p.uiVisible), {
        "aria-label": `${p.name} の${p.uiVisible ? "画面を閉じる" : "画面を開く"}`, "data-fk": fk("ui"),
      }));
    }
    actions.append(
      iconButton("chevron-up", `${p.name} を上へ移動`, () => movePlugin(p.id, p.id - 1), { disabled: index === 0, "data-fk": fk("up") }),
      iconButton("chevron-down", `${p.name} を下へ移動`, () => movePlugin(p.id, p.id + 1), { disabled: index === count - 1, "data-fk": fk("down") }),
      iconButton("trash-2", `${p.name} を削除`, () => { store.confirmRemoveId = p.id; store.pendingFocus = fk("rm-go"); emit("pluginState"); }, { "data-fk": fk("rm") }),
    );
  }
  const meter = meterEl(`p:${p.id}`);
  return h("li", { class: selected ? "selected" : null }, selectBtn, actions, meter);
}

function render() {
  const root = $("#rack");
  const active = document.activeElement;
  let focusKey = store.pendingFocus;
  if (!focusKey && active && root.contains(active)) focusKey = active.dataset.fk;
  store.pendingFocus = null;

  root.replaceChildren();
  const plugins = store.plugins;
  if (plugins.length) {
    root.append(h("ol", { class: "rack-list", "aria-label": "上から下の順に処理されます" },
      plugins.map((p, i) => row(p, i, plugins.length))));
    root.append(h("div", { class: "rack-footer" }, addButton()));
  } else if (!store.engine || store.engine.starting) {
    root.append(h("div", { class: "empty" },
      h("p", { role: "status" }, "エンジンを起動しています。前回のプロジェクトがあれば、続けてプラグインを読み込みます。")));
  } else {
    root.append(h("div", { class: "empty" },
      h("p", null, "プラグインがありません。追加するとここに信号の流れ順に並びます。"),
      addButton()));
  }

  if (focusKey) {
    let el = root.querySelector(`[data-fk="${CSS.escape(focusKey)}"]`);
    if (el?.disabled) {
      const [kind, id] = focusKey.split(":");
      el = root.querySelector(`[data-fk="${kind === "up" ? "down" : "up"}:${id}"]`);
    }
    el?.focus();
  }
}

export function initRack() {
  on("plugins", render);
  on("engine", render);
  on("selection", render);
  on("pluginState", render);
  render();
}
