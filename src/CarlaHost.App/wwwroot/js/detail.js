import { h, $, throttle, fmtNum, pct } from "./dom.js";
import { oscLine, oscPanel } from "./osc.js";
import { t } from "./i18n.js";

// 選んだプラグインの詳細（音量・Dry/Wet・パラメータ）。受け身のビュー。
// 選んだプラグインとパラメータの構成が同じなら作り直さず、値だけを書き換える（作り直すとドラッグとフォーカスが切れる）

function withUnit(text, unit) {
  const s = text ?? "";
  return unit && !s.includes(unit) ? `${s} ${unit}`.trim() : s;
}

/*
 * 1 行分のコントロール。スライダー（または真偽値のチェックボックス）、現在値のテキスト、OSC アドレス。
 * ドラッグ中は外から届いた値でつまみを動かさない（表示の文字だけ更新する）。
 */
function controlRow(cfg) {
  const inputId = `ctl-${cfg.key}-${cfg.pluginId}`.replace(/[^a-z0-9-]/gi, "_");
  let dragging = false;

  const out = h("output", { class: "param-text", for: inputId }, withUnit(cfg.text, cfg.unit));
  const osc = oscLine(cfg.address(cfg.value), t("detail.copyAddress", { name: cfg.name }), cfg.onCopyFailed);
  const sender = throttle((v) => cfg.send(v), 33);

  let input;
  let shownText = null;
  const showText = (text) => {
    const s = withUnit(text, cfg.unit);
    if (s === shownText) return; // 同じなら DOM を書かない（描画のたびに全行で呼ばれる）
    shownText = s;
    out.textContent = s;
    if (cfg.kind !== "checkbox") input.setAttribute("aria-valuetext", s);
  };
  if (cfg.kind === "checkbox") {
    input = h("input", { type: "checkbox", id: inputId });
    input.checked = cfg.value > cfg.min;
    input.addEventListener("change", () => {
      const v = input.checked ? cfg.max : cfg.min;
      osc.set(cfg.address(v));
      sender.call(v);
      sender.flush();
    });
  } else {
    input = h("input", { type: "range", id: inputId, min: cfg.min, max: cfg.max, step: cfg.step });
    input.value = String(cfg.value);
    input.addEventListener("input", () => {
      dragging = true;
      const v = Number(input.value);
      osc.set(cfg.address(v));
      if (cfg.localText) showText(cfg.localText(v)); // 音量・Dry/Wet は手元で文字にできる
      sender.call(v);
    });
    input.addEventListener("change", () => {
      dragging = false;
      sender.flush();
    });
    input.addEventListener("blur", () => { dragging = false; });
  }
  showText(cfg.text);

  const label = h("label", { class: "param-name", for: inputId }, cfg.name,
    cfg.rangeNote ? h("span", { class: "param-range num" }, cfg.rangeNote) : null);
  const li = h("li", { "data-search": cfg.name.toLowerCase() },
    h("div", { class: "param-row" }, label, h("div", { class: "param-control" }, input, out), osc.el));

  return {
    el: li,
    set(v, text) {
      if (dragging) {
        if (!cfg.localText && text != null) showText(text);
        return;
      }
      if (cfg.kind === "checkbox") input.checked = v > cfg.min;
      else if (input.value !== String(v)) input.value = String(v);
      if (text != null) showText(text);
      osc.set(cfg.address(v));
    },
  };
}

export function mountDetail(dispatch) {
  const root = $("#detail");
  let rows = new Map(); // "param:<id>" | "volume" | "drywet" -> row
  let activeTag = null;
  let lastKey = null;
  let lastPluginKey = null;
  let filterText = "";
  const onCopyFailed = () => dispatch({ type: "error", message: t("detail.copyFailed") });

  function build({ plugin, rackGen, client }) {
    rows = new Map();
    const base = `/${client}/${plugin.id}`;
    const common = { pluginId: plugin.id, onCopyFailed };
    // 送るときに、作ったときのラックの世代を付ける（並びが変わった後の古い送信は Presenter が捨てる）
    const send = (type, extra) => (value) => dispatch({ type, gen: rackGen, id: plugin.id, value, ...extra });

    activeTag = h("span", { class: "tag" }, plugin.active ? "ON" : "OFF");
    const head = h("header", { class: "detail-head" },
      h("h2", null, plugin.name),
      h("div", { class: "detail-head-meta" },
        plugin.maker ? h("span", { class: "wrap" }, plugin.maker) : null,
        h("span", { class: "tag" }, plugin.type),
        activeTag));

    const vol = controlRow({
      ...common, key: "volume", name: t("detail.volume"), kind: "range", min: 0, max: 1.27, step: 0.01, value: plugin.volume,
      text: pct(plugin.volume), localText: pct, unit: "", rangeNote: t("detail.range", { min: 0, max: "127 %" }),
      address: (v) => `${base}/set_volume ${fmtNum(v)}`, send: send("volume"),
    });
    const dw = controlRow({
      ...common, key: "drywet", name: "Dry/Wet", kind: "range", min: 0, max: 1, step: 0.01, value: plugin.dryWet,
      text: pct(plugin.dryWet), localText: pct, unit: "", rangeNote: t("detail.range", { min: 0, max: "100 %" }),
      address: (v) => `${base}/set_drywet ${fmtNum(v)}`, send: send("drywet"),
    });
    rows.set("volume", vol);
    rows.set("drywet", dw);
    const mix = h("section", { "aria-labelledby": "mix-h" },
      h("div", { class: "section-head" }, h("h3", { id: "mix-h" }, t("detail.mix"))),
      h("ul", { class: "param-list" }, vol.el, dw.el));

    const params = plugin.parameters || [];
    const list = h("ul", { class: "param-list" });
    for (const p of params) {
      const row = controlRow({
        ...common, key: `param-${p.id}`, name: p.name, unit: p.unit, text: p.text, value: p.value,
        kind: p.isBoolean ? "checkbox" : "range", min: p.min, max: p.max,
        step: p.isInteger ? 1 : "any",
        rangeNote: p.isBoolean ? "" : t("detail.range", { min: fmtNum(p.min), max: fmtNum(p.max) }),
        address: (v) => `${base}/set_parameter_value ${p.id} ${fmtNum(v)}`,
        send: send("param", { paramId: p.id }),
      });
      rows.set(`param:${p.id}`, row);
      list.append(row.el);
    }

    const empty = h("p", { class: "muted", hidden: true, role: "status" }, t("detail.noMatch"));
    const apply = () => {
      const q = filterText.trim().toLowerCase();
      let shown = 0;
      for (const li of list.children) {
        const ok = !q || li.dataset.search.includes(q);
        li.hidden = !ok;
        if (ok) shown++;
      }
      empty.hidden = shown > 0 || params.length === 0;
    };

    const headRow = h("div", { class: "section-head" }, h("h3", { id: "params-h" }, t("detail.parameters", { count: params.length })));
    if (params.length > 12) {
      const search = h("input", { type: "search", id: "param-search", autocomplete: "off" });
      search.value = filterText;
      search.addEventListener("input", () => { filterText = search.value; apply(); });
      headRow.append(h("div", { class: "field" }, h("label", { for: "param-search" }, t("detail.filter")), search));
    }
    apply();

    const paramSec = h("section", { "aria-labelledby": "params-h" }, headRow,
      params.length ? list : h("p", { class: "muted" }, t("detail.noParameters")), empty);
    return h("div", { class: "detail-inner" }, head, mix, paramSec);
  }

  function update(plugin) {
    rows.get("volume")?.set(plugin.volume, pct(plugin.volume));
    rows.get("drywet")?.set(plugin.dryWet, pct(plugin.dryWet));
    for (const p of plugin.parameters || []) rows.get(`param:${p.id}`)?.set(p.value, p.text);
    const tag = plugin.active ? "ON" : "OFF";
    if (activeTag && activeTag.textContent !== tag) activeTag.textContent = tag;
  }

  // パラメータの構成（値は含まない）。一覧は受け取ったときに配列ごと入れ替わり、値はその場で書き換わるので、配列ごとに 1 回だけ作る
  const paramSigs = new WeakMap();
  function paramSig(params) {
    let sig = paramSigs.get(params);
    if (sig === undefined) {
      sig = JSON.stringify(params.map((p) => [p.id, p.name, p.min, p.max, p.isBoolean, p.isInteger]));
      paramSigs.set(params, sig);
    }
    return sig;
  }

  function emptyView({ hasPlugins, engine, client }) {
    const inner = h("div", { class: "detail-inner" });
    if (!hasPlugins) {
      inner.append(h("div", { class: "empty" },
        h("p", null, t("detail.emptyRack")),
        h("button", { type: "button", class: "btn btn-primary", onclick: () => dispatch({ type: "openAdd" }) }, t("add.title"))));
    } else {
      inner.append(h("p", null, t("detail.selectHint")));
    }
    inner.append(oscPanel(engine, client, onCopyFailed));
    return inner;
  }

  return {
    render(props) {
      const { plugin, rackGen, hasPlugins, engine, client, lang } = props;
      const osc = [engine?.osc?.enabled, engine?.osc?.urlUdp, engine?.osc?.urlTcp];
      const key = plugin
        ? JSON.stringify([lang, rackGen, plugin.id, plugin.name, plugin.type, plugin.maker, client]) + (plugin.parameters ? paramSig(plugin.parameters) : "")
        : JSON.stringify([lang, null, hasPlugins, client, osc]);
      if (key !== lastKey) {
        lastKey = key;
        const pluginKey = plugin ? `${plugin.id}\n${plugin.name}` : null;
        if (pluginKey !== lastPluginKey) filterText = ""; // 別のプラグインを選んだら絞り込みを消す
        lastPluginKey = pluginKey;
        // 作り直す前にフォーカスしていた入力欄（id で探せる）へ戻す
        const activeId = root.contains(document.activeElement) ? document.activeElement.id : null;
        activeTag = null;
        root.replaceChildren(plugin ? build(props) : emptyView(props));
        if (activeId) document.getElementById(activeId)?.focus();
        if (!plugin) rows = new Map();
      }
      if (plugin) update(plugin);
    },
  };
}
