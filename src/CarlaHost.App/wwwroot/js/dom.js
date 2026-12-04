import { icon } from "./icons.js";
import { t } from "./i18n.js";

export const DEFAULT_CLIENT = "Chainlet";

// 文字列は常に textNode / setAttribute 経由で入れる（innerHTML は使わない）
export function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k === "class") el.className = v;
    else if (k.startsWith("on") && typeof v === "function") el.addEventListener(k.slice(2), v);
    else if (v === true) el.setAttribute(k, "");
    else el.setAttribute(k, String(v));
  }
  for (const c of children.flat(Infinity)) {
    if (c == null || c === false) continue;
    el.append(c.nodeType ? c : document.createTextNode(String(c)));
  }
  return el;
}

export const $ = (sel, root = document) => root.querySelector(sel);

export function iconButton(iconName, label, onclick, extra = {}) {
  return h("button", { type: "button", class: "btn btn-icon", "aria-label": label, onclick, ...extra }, icon(iconName));
}

export function textButton(label, onclick, extra = {}) {
  return h("button", { type: "button", class: "btn", onclick, ...extra }, label);
}

/** 描き直した後、data-fk が key の要素へフォーカスを移す。無効なら fallback の key を試す。 */
export function focusKey(root, key, fallback) {
  if (!key) return;
  let el = root.querySelector(`[data-fk="${CSS.escape(key)}"]`);
  if ((!el || el.disabled) && fallback) el = root.querySelector(`[data-fk="${CSS.escape(fallback)}"]`);
  el?.focus();
}

/**
 * ダイアログの開閉を Presenter に任せるための配線。閉じるボタンと Esc は意図として送るだけで、閉じるかは Presenter が決める。
 * 返す関数に props の open を渡すと、それに合わせて開け閉めする。
 */
export function bindDialog(dlg, closeBtn, dispatch, name) {
  closeBtn.append(icon("x"));
  closeBtn.addEventListener("click", () => dispatch({ type: "closeDialog", name }));
  dlg.addEventListener("cancel", (e) => {
    e.preventDefault();
    dispatch({ type: "closeDialog", name });
  });
  // Esc を続けて押すと、cancel を止めても閉じられることがある。そのときも Presenter に伝える（閉じてはいけないときは開き直す）
  dlg.addEventListener("close", () => {
    if (dlg.dataset.closing !== "1") dispatch({ type: "closeDialog", name });
    dlg.dataset.closing = "";
  });
  return (open) => {
    if (open && !dlg.open) dlg.showModal();
    else if (!open && dlg.open) {
      dlg.dataset.closing = "1";
      dlg.close();
    }
  };
}

/** select の選択肢を入れ直す。current が一覧に無ければ、そう書き添えて足す。 */
export function fillSelect(select, options, current) {
  select.replaceChildren();
  const list = [...options];
  if (current != null && !list.some((o) => o.value === current)) list.push({ value: current, label: t("common.notInList", { value: current }) });
  for (const o of list) {
    const opt = document.createElement("option");
    opt.value = o.value;
    opt.textContent = o.label;
    select.append(opt);
  }
  if (current != null) select.value = current;
}

export function throttle(fn, ms) {
  let last = 0;
  let timer = null;
  let pending = false;
  let args = [];
  function run() {
    clearTimeout(timer);
    timer = null;
    pending = false;
    last = performance.now();
    fn(...args);
  }
  return {
    call(...a) {
      args = a;
      pending = true;
      const wait = ms - (performance.now() - last);
      if (wait <= 0) run();
      else if (!timer) timer = setTimeout(run, wait);
    },
    flush() {
      if (pending) run();
    },
  };
}

export function fmtNum(v) {
  if (Number.isInteger(v)) return String(v);
  return String(+Number(v).toFixed(4));
}

export const pct = (v) => `${Math.round(v * 100)} %`;

export function latencyMs(engine) {
  if (!engine || !engine.running || !engine.sampleRate || !engine.bufferSize) return null;
  return (engine.bufferSize / engine.sampleRate) * 1000;
}

export function baseName(path) {
  return path ? String(path).split(/[\\/]/).pop() : "";
}
