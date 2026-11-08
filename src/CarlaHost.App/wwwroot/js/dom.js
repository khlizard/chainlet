import { icon } from "./icons.js";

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

export function latencyMs(engine) {
  if (!engine || !engine.running || !engine.sampleRate || !engine.bufferSize) return null;
  return (engine.bufferSize / engine.sampleRate) * 1000;
}

export function baseName(path) {
  return path ? String(path).split(/[\\/]/).pop() : "";
}
