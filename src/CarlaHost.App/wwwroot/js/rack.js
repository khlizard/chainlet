import { h, $, iconButton, textButton, focusKey } from "./dom.js";
import { icon } from "./icons.js";
import { meterEl } from "./meters.js";
import { t } from "./i18n.js";

// プラグインラック。受け身のビュー。
// 並び・選択・削除の確認が変わったときだけ作り直し、ON/OFF と「画面を開く/閉じる」はその場で書き換える
// （値が届くたびに作り直すと、押した瞬間に作り直されたボタンのクリックが消える）。
// 処理中もボタンは無効にしない（無効にするとフォーカスが外れる）。処理中の操作は Presenter が受け付けない

export function mountRack(dispatch) {
  const root = $("#rack");
  let lastKey = null;
  const toggles = new Map(); // id -> { on, ui }

  function row(p, index, count, { selectedId, confirmId }) {
    const fk = (k) => `${k}:${p.id}`;
    const selected = p.id === selectedId;
    const selectBtn = h("button", {
      type: "button", class: "rack-select", "aria-current": selected ? "true" : null, "data-fk": fk("sel"),
      onclick: () => dispatch({ type: "select", id: p.id }),
    },
    h("span", { class: "rack-main" },
      h("span", { class: "rack-index num" }, p.id),
      h("span", { class: "rack-name" }, p.name, selected ? h("span", { class: "rack-selected" }, t("rack.selected")) : null),
      h("span", { class: "tag" }, p.type),
      p.maker ? h("span", { class: "rack-maker" }, p.maker) : null));

    const actions = h("div", { class: "rack-actions" });
    if (confirmId === p.id) {
      const q = `rm-q-${p.id}`;
      actions.append(
        h("span", { id: q }, t("rack.removeQ")),
        h("button", {
          type: "button", class: "btn btn-danger", "data-fk": fk("rm-go"), "aria-describedby": q,
          onclick: () => dispatch({ type: "confirmRemove" }),
        }, t("rack.removeGo")),
        textButton(t("common.cancel"), () => dispatch({ type: "cancelConfirm" }), { "data-fk": fk("rm-cancel") }),
      );
    } else {
      const on = h("button", {
        type: "button", class: "btn toggle", role: "switch", "data-fk": fk("on"),
        onclick: () => dispatch({ type: "toggleActive", id: p.id }),
      });
      actions.append(on);
      let ui = null;
      if (p.hasCustomUi) {
        ui = textButton("", () => dispatch({ type: "toggleUi", id: p.id }), { "data-fk": fk("ui") });
        actions.append(ui);
      }
      toggles.set(p.id, { on, ui });
      actions.append(
        iconButton("chevron-up", t("rack.moveUp", { name: p.name }), () => dispatch({ type: "move", id: p.id, dir: "up" }), { disabled: index === 0, "data-fk": fk("up") }),
        iconButton("chevron-down", t("rack.moveDown", { name: p.name }), () => dispatch({ type: "move", id: p.id, dir: "down" }), { disabled: index === count - 1, "data-fk": fk("down") }),
        iconButton("trash-2", t("rack.remove", { name: p.name }), () => dispatch({ type: "askRemove", id: p.id }), { "data-fk": fk("rm") }),
      );
    }
    return h("li", { class: selected ? "selected" : null }, selectBtn, actions, meterEl(`p:${p.id}`));
  }

  // ON/OFF・画面の開閉の表示（作り直さずに書き換える）
  function patchToggles(plugins) {
    for (const p of plugins) {
      const tg = toggles.get(p.id);
      if (!tg) continue;
      tg.on.textContent = p.active ? "ON" : "OFF";
      tg.on.setAttribute("aria-checked", p.active ? "true" : "false");
      tg.on.setAttribute("aria-label", p.active ? t("rack.activeOnAria", { name: p.name }) : t("rack.activeOffAria", { name: p.name }));
      if (tg.ui) {
        tg.ui.textContent = p.uiVisible ? t("rack.closeUi") : t("rack.openUi");
        tg.ui.setAttribute("aria-label", p.uiVisible ? t("rack.closeUiAria", { name: p.name }) : t("rack.openUiAria", { name: p.name }));
      }
    }
  }

  function rebuild(props) {
    const { plugins, starting } = props;
    toggles.clear();
    root.replaceChildren();
    if (plugins.length) {
      root.append(h("ol", { class: "rack-list", "aria-label": t("rack.listAria") },
        plugins.map((p, i) => row(p, i, plugins.length, props))));
      root.append(h("div", { class: "rack-footer" }, addButton()));
    } else if (starting) {
      root.append(h("div", { class: "empty" },
        h("p", { role: "status" }, t("rack.starting"))));
    } else {
      root.append(h("div", { class: "empty" },
        h("p", null, t("rack.empty")),
        addButton()));
    }
  }

  function addButton() {
    return h("button", { type: "button", class: "btn btn-primary", "data-fk": "add", onclick: () => dispatch({ type: "openAdd" }) }, icon("plus"), t("add.title"));
  }

  return {
    render(props) {
      const { plugins, selectedId, confirmId, starting, focus, lang } = props;
      const key = JSON.stringify([lang, plugins.map((p) => [p.id, p.name, p.type, p.maker, p.hasCustomUi]), selectedId, confirmId, starting]);
      if (key !== lastKey) {
        // 作り直しても、フォーカスしていたボタンへ戻す
        const active = document.activeElement;
        const keep = !focus && active && root.contains(active) ? active.dataset.fk : null;
        lastKey = key;
        rebuild(props);
        const target = focus || keep;
        if (target) {
          // 一番上・下へ動かしてボタンが無効になったら、反対向きのボタンへ
          const [kind, id] = target.split(":");
          focusKey(root, target, kind === "up" ? `down:${id}` : kind === "down" ? `up:${id}` : "add");
        }
      } else if (focus) {
        focusKey(root, focus);
      }
      patchToggles(plugins);
    },
  };
}
