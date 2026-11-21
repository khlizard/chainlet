import { request } from "./bridge.js";
import { store } from "./store.js";
import { run } from "./actions.js";

// テーマ（自動 / ライト / ダーク）。実際の切り替えは C# 側が WebView2 の配色とタイトルバーに反映する。
// 選ぶ場所はメインメニュー（menu.js）
export const THEMES = [["auto", "自動"], ["light", "ライト"], ["dark", "ダーク"]];

const listeners = [];

export function currentTheme() {
  return store.settings?.theme || "auto";
}

// 表示の更新（メニューのラジオ項目など）を登録する
export function onThemeChange(fn) {
  listeners.push(fn);
}

export function syncTheme() {
  for (const fn of listeners) fn(currentTheme());
}

export async function setTheme(theme) {
  const s = await run(() => request("setTheme", { theme }));
  if (s) store.settings = s;
  syncTheme();
}
