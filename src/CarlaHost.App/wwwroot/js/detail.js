import { request } from "./bridge.js";
import { h, $, throttle, fmtNum } from "./dom.js";
import { store, on, selectedPlugin, showError } from "./store.js";
import { oscLine, oscPanel } from "./osc.js";
import { openAdd } from "./addplugin.js";

let rows = new Map(); // "param:<id>" | "volume" | "drywet" -> row
let filterText = "";
let builtKeyId;

function withUnit(text, unit) {
  const t = text ?? "";
  return unit && !t.includes(unit) ? `${t} ${unit}`.trim() : t;
}

/*
 * 1 行分のコントロール。スライダー（または真偽値のチェックボックス）、現在値のテキスト、OSC アドレス。
 * ドラッグ中は外部からの更新（set）を無視する。
 */
function controlRow(cfg) {
  const inputId = `ctl-${cfg.key}-${cfg.plugin.id}`.replace(/[^a-z0-9-]/gi, "_");
  let dragging = false;
  let value = cfg.value;

  const out = h("output", { class: "param-text", for: inputId }, withUnit(cfg.text, cfg.unit));
  const osc = oscLine(cfg.address(value), `${cfg.name} の OSC アドレスをコピー`);

  const sender = throttle(async (v) => {
    try {
      const t = await cfg.send(v);
      if (t != null) out.textContent = withUnit(t, cfg.unit);
    } catch (e) {
      showError(e.message || String(e));
    }
  }, 33);

  let input;
  if (cfg.kind === "checkbox") {
    input = h("input", { type: "checkbox", id: inputId });
    input.checked = value > cfg.min;
    input.addEventListener("change", () => {
      value = input.checked ? cfg.max : cfg.min;
      osc.set(cfg.address(value));
      sender.call(value);
      sender.flush();
    });
  } else {
    input = h("input", { type: "range", id: inputId, min: cfg.min, max: cfg.max, step: cfg.step });
    input.value = String(value);
    input.addEventListener("input", () => {
      dragging = true;
      value = Number(input.value);
      osc.set(cfg.address(value));
      sender.call(value);
    });
    input.addEventListener("change", () => {
      dragging = false;
      sender.flush();
    });
    input.addEventListener("blur", () => { dragging = false; });
  }

  const label = h("label", { class: "param-name", for: inputId }, cfg.name,
    cfg.rangeNote ? h("span", { class: "param-range num" }, cfg.rangeNote) : null);
  const li = h("li", { "data-search": cfg.name.toLowerCase() },
    h("div", { class: "param-row" }, label, h("div", { class: "param-control" }, input, out), osc.el));

  return {
    el: li,
    set(v, text) {
      if (dragging) return;
      value = v;
      if (cfg.kind === "checkbox") input.checked = v > cfg.min;
      else input.value = String(v);
      if (text != null) out.textContent = withUnit(text, cfg.unit);
      osc.set(cfg.address(v));
    },
  };
}

function client() {
  return store.engine?.clientName || "Chainlet";
}

function buildDetail(plugin) {
  rows = new Map();
  const c = client();
  const base = `/${c}/${plugin.id}`;

  const head = h("header", { class: "detail-head" },
    h("h2", null, plugin.name),
    h("div", { class: "detail-head-meta" },
      plugin.maker ? h("span", { class: "wrap" }, plugin.maker) : null,
      h("span", { class: "tag" }, plugin.type),
      h("span", { class: "tag" }, plugin.active ? "ON" : "OFF")));

  const mixList = h("ul", { class: "param-list first-border" });
  const pct = (v) => `${Math.round(v * 100)} %`;
  const vol = controlRow({
    key: "volume", plugin, name: "音量", kind: "range", min: 0, max: 1.27, step: 0.01, value: plugin.volume,
    text: pct(plugin.volume), unit: "", rangeNote: "0〜127 %",
    address: (v) => `${base}/set_volume ${fmtNum(v)}`,
    send: async (v) => { await request("setVolume", { pluginId: plugin.id, value: v }); plugin.volume = v; return pct(v); },
  });
  const dw = controlRow({
    key: "drywet", plugin, name: "Dry/Wet", kind: "range", min: 0, max: 1, step: 0.01, value: plugin.dryWet,
    text: pct(plugin.dryWet), unit: "", rangeNote: "0〜100 %",
    address: (v) => `${base}/set_drywet ${fmtNum(v)}`,
    send: async (v) => { await request("setDryWet", { pluginId: plugin.id, value: v }); plugin.dryWet = v; return pct(v); },
  });
  rows.set("volume", vol);
  rows.set("drywet", dw);
  mixList.append(vol.el, dw.el);

  const mix = h("section", { "aria-labelledby": "mix-h" },
    h("div", { class: "section-head" }, h("h3", { id: "mix-h" }, "音量と Dry/Wet")), mixList);

  const params = plugin.parameters || [];
  const list = h("ul", { class: "param-list first-border" });
  for (const p of params) {
    const row = controlRow({
      key: `param-${p.id}`, plugin, name: p.name, unit: p.unit, text: p.text, value: p.value,
      kind: p.isBoolean ? "checkbox" : "range", min: p.min, max: p.max,
      step: p.isInteger ? 1 : "any",
      rangeNote: p.isBoolean ? "" : `${fmtNum(p.min)}〜${fmtNum(p.max)}`,
      address: (v) => `${base}/set_parameter_value ${p.id} ${fmtNum(v)}`,
      send: async (v) => {
        const r = await request("setParameter", { pluginId: plugin.id, paramId: p.id, value: v });
        p.value = v;
        if (r && r.text != null) p.text = r.text;
        return r?.text;
      },
    });
    rows.set(`param:${p.id}`, row);
    list.append(row.el);
  }

  const empty = h("p", { class: "muted", hidden: true, role: "status" }, "該当するパラメータがありません。");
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

  const headRow = h("div", { class: "section-head" }, h("h3", null, `パラメータ（${params.length}）`));
  if (params.length > 12) {
    const search = h("input", { type: "search", id: "param-search", autocomplete: "off" });
    search.value = filterText;
    search.addEventListener("input", () => { filterText = search.value; apply(); });
    headRow.append(h("div", { class: "field" }, h("label", { for: "param-search" }, "絞り込み"), search));
  }
  apply();

  const paramSec = h("section", { "aria-labelledby": "params-h" }, headRow, params.length ? list : h("p", { class: "muted" }, "入力パラメータがありません。"), empty);
  headRow.firstChild.id = "params-h";

  return h("div", { class: "detail-inner" }, head, mix, paramSec);
}

function render() {
  const root = $("#detail");
  const plugin = selectedPlugin();
  if (plugin?.id !== builtKeyId) filterText = "";
  builtKeyId = plugin?.id;
  root.replaceChildren();
  rows = new Map();
  if (plugin) {
    root.append(buildDetail(plugin));
    return;
  }
  const inner = h("div", { class: "detail-inner" });
  if (store.plugins.length === 0) {
    inner.append(h("div", { class: "empty" },
      h("p", null, "プラグインを追加するとパラメータを操作できます。"),
      h("button", { type: "button", class: "btn btn-primary", onclick: openAdd }, "プラグインを追加")));
  } else {
    inner.append(h("p", null, "左のラックからプラグインを選択"));
  }
  inner.append(oscPanel());
  root.append(inner);
}

function onParameterChanged(d) {
  const plugin = store.plugins.find((p) => p.id === d.pluginId);
  const p = plugin?.parameters?.find((q) => q.id === d.paramId);
  if (!p) return;
  p.value = d.value;
  if (d.text != null) p.text = d.text;
  if (selectedPlugin()?.id === d.pluginId) rows.get(`param:${d.paramId}`)?.set(d.value, d.text);
}

function onPluginState() {
  const plugin = selectedPlugin();
  if (!plugin) return;
  rows.get("volume")?.set(plugin.volume, `${Math.round(plugin.volume * 100)} %`);
  rows.get("drywet")?.set(plugin.dryWet, `${Math.round(plugin.dryWet * 100)} %`);
  const tags = document.querySelectorAll("#detail .detail-head-meta .tag");
  if (tags[1]) tags[1].textContent = plugin.active ? "ON" : "OFF";
}

let lastEngineKey = "";
function onEngine() {
  const e = store.engine;
  const k = `${e?.clientName}|${e?.osc?.enabled}|${e?.osc?.urlUdp}|${e?.osc?.urlTcp}`;
  if (k === lastEngineKey) return;
  lastEngineKey = k;
  render();
}

export function initDetail() {
  on("plugins", render);
  on("selection", render);
  on("engine", onEngine);
  on("pluginState", onPluginState);
  render();
}

export { onParameterChanged };
