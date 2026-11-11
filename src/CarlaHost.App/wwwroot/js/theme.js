import { request } from "./bridge.js";
import { $ } from "./dom.js";
import { store } from "./store.js";
import { run } from "./actions.js";

// テーマ（自動 / ライト / ダーク）。実際の切り替えは C# 側が WebView2 の配色とタイトルバーに反映する
export function syncTheme() {
  $("#theme-select").value = store.settings?.theme || "auto";
}

export function initTheme() {
  $("#theme-select").addEventListener("change", async (ev) => {
    const s = await run(() => request("setTheme", { theme: ev.target.value }));
    if (s) store.settings = s;
    syncTheme();
  });
}
