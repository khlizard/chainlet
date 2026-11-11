import { h } from "./dom.js";
import { store, on } from "./store.js";

// 音量ゲージ。levels イベント（線形 0〜1 のピーク）を受け、DOM を直接書き換える。
// ラックは操作のたびに作り直されるので、要素は毎フレーム data-meter で引き直す。
const MIN_DB = -60;
const HOT_DB = -6;
const FALL_DB_PER_SEC = 30;
const CLIP_MS = 2000;
const FRAME_MS = 33; // 描画は毎秒 30 回まで（画面の更新のたびに描くと GPU を使いすぎる）

const target = new Map(); // key -> [L, R]（dB を 0〜1 に直した値）
const shown = new Map();
const clipUntil = new Map();
let raf = 0;
let last = 0;
const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

function norm(v) {
  if (!(v > 0)) return 0;
  const db = 20 * Math.log10(v);
  return db <= MIN_DB ? 0 : Math.min(1, 1 - db / MIN_DB);
}
const HOT = 1 - HOT_DB / MIN_DB;

export function meterEl(key) {
  const bar = () => h("span", { class: "meter-bar" }, h("span", { class: "meter-fill" }));
  return h("span", { class: "meter", "data-meter": key, "aria-hidden": "true" },
    h("span", { class: "meter-bars" }, bar(), bar()),
    h("span", { class: "meter-clip" }, "CLIP"));
}

function put(key, l, r, now) {
  target.set(key, [norm(l), norm(r)]);
  if (l >= 1 || r >= 1) clipUntil.set(key, now + CLIP_MS);
}

export function onLevels(d) {
  const now = performance.now();
  const rack = d?.rack || [0, 0, 0, 0];
  put("in", rack[0], rack[1], now);
  put("out", rack[2], rack[3], now);
  const seen = new Set(["in", "out"]);
  (d?.plugins || []).forEach((p, i) => {
    put(`p:${i}`, p[0], p[1], now);
    seen.add(`p:${i}`);
  });
  for (const k of target.keys()) if (!seen.has(k)) target.set(k, [0, 0]);
  start();
}

function start() {
  if (raf) return;
  last = performance.now() - FRAME_MS;
  raf = requestAnimationFrame(frame);
}

function frame(now) {
  raf = 0;
  if (now - last < FRAME_MS - 4) {
    raf = requestAnimationFrame(frame);
    return;
  }
  const fall = reduced.matches ? 1 : (Math.max(0, now - last) / 1000) * (FALL_DB_PER_SEC / -MIN_DB);
  last = now;
  let busy = false;
  for (const [key, t] of target) {
    const s = shown.get(key) || [0, 0];
    const v = [Math.max(t[0], s[0] - fall), Math.max(t[1], s[1] - fall)];
    shown.set(key, v);
    if (v[0] > t[0] || v[1] > t[1]) busy = true;
  }
  for (const [key, until] of clipUntil) {
    if (until > now) busy = true;
    else clipUntil.delete(key);
  }
  for (const el of document.querySelectorAll("[data-meter]")) {
    const key = el.dataset.meter;
    const v = shown.get(key) || [0, 0];
    const fills = el.querySelectorAll(".meter-fill");
    for (let i = 0; i < 2; i++) {
      fills[i].style.transform = `scaleX(${v[i].toFixed(3)})`;
      fills[i].classList.toggle("hot", v[i] > HOT);
    }
    el.querySelector(".meter-clip").classList.toggle("on", clipUntil.has(key));
  }
  if (busy) raf = requestAnimationFrame(frame);
}

function reset() {
  for (const k of target.keys()) target.set(k, [0, 0]);
  start();
}

export function initMeters() {
  // 停止中は 0 に戻す。ラックを作り直した直後も、いまの値を描き直す
  on("engine", () => { if (!store.engine?.running) reset(); });
  for (const t of ["plugins", "selection", "pluginState"]) on(t, start);
}
