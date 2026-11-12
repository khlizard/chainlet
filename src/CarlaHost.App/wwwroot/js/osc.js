import { h, iconButton } from "./dom.js";
import { store, showError } from "./store.js";

// シグネチャ：OSC アドレスの等幅表示とコピー
export function oscLine(text, label = "OSC アドレスをコピー") {
  let current = text;
  let timer = null;
  const code = h("code", { class: "osc-code" }, text);
  const status = h("span", { class: "copied", role: "status" });
  const btn = iconButton("copy", label, async () => {
    try {
      await navigator.clipboard.writeText(current);
    } catch {
      showError("クリップボードにコピーできませんでした");
      return;
    }
    status.textContent = "コピー済み";
    clearTimeout(timer);
    timer = setTimeout(() => { status.textContent = ""; }, 1500);
  });
  const el = h("div", { class: "osc" }, code, btn, status);
  return {
    el,
    set(t) {
      current = t;
      code.textContent = t;
    },
  };
}

const METHODS = [
  ["set_parameter_value i f", "パラメータ番号、実値（正規化値ではない）"],
  ["set_parameter_value/<番号> f", "値を1つしか送れない送信側向け。整数や真偽値でもよい"],
  ["set_active i", "0（バイパス）または 1。小数や真偽値でもよい"],
  ["toggle_active", "押すたびに ON/OFF を切り替える。引数なし、または 0 以外の値（0 は無視）"],
  ["toggle_parameter/<番号>", "押すたびに、パラメータを最小値と最大値の間で切り替える。引数は toggle_active と同じ"],
  ["set_volume f", "0〜1.27"],
  ["set_drywet f", "0〜1"],
  ["note_on i i i", "チャンネル、ノート、ベロシティ"],
  ["note_off i i", "チャンネル、ノート"],
];

const IO_METHODS = [
  ["input/set_active i", "入力の OFF（0＝無音）/ ON（1）"],
  ["output/set_active i", "出力の OFF（0＝無音）/ ON（1）"],
  ["input/toggle_active", "入力を押すたびに切り替える"],
  ["output/toggle_active", "出力を押すたびに切り替える"],
];

export function oscPanel() {
  const e = store.engine;
  const client = e?.clientName || "Chainlet";
  const sec = h("section", { class: "osc-panel", "aria-labelledby": "osc-h" }, h("h2", { id: "osc-h" }, "OSC 設定"));
  if (!e?.osc?.enabled) {
    sec.append(h("p", { class: "muted" }, "OSC は無効です。オーディオ設定で有効にできます。"));
    return sec;
  }
  const dl = h("dl", { class: "osc-grid" });
  dl.append(h("dt", null, "UDP URL"), h("dd", null, e.osc.urlUdp ? oscLine(e.osc.urlUdp, "UDP URL をコピー").el : "なし"));
  dl.append(h("dt", null, "TCP URL"), h("dd", null, e.osc.urlTcp ? oscLine(e.osc.urlTcp, "TCP URL をコピー").el : "なし"));
  dl.append(h("dt", null, "クライアント名"), h("dd", null, client));
  sec.append(dl);

  const table = h("table", { class: "cheat" },
    h("caption", { class: "visually-hidden" }, "主な OSC メソッド"),
    h("thead", null, h("tr", null, h("th", { scope: "col" }, "アドレスと引数"), h("th", { scope: "col" }, "引数の意味"))),
    h("tbody", null, METHODS.map(([m, d]) => h("tr", null, h("td", { class: "addr" }, `/${client}/<pluginId>/${m}`), h("td", null, d)))));
  sec.append(table);

  // ラック全体の入力・出力（OFF は無音）
  const io = h("table", { class: "cheat" },
    h("caption", { class: "visually-hidden" }, "入力・出力の OSC メソッド"),
    h("thead", null, h("tr", null, h("th", { scope: "col" }, "アドレスと引数"), h("th", { scope: "col" }, "動作"))),
    h("tbody", null, IO_METHODS.map(([m, d]) => h("tr", null, h("td", { class: "addr" }, `/${client}/${m}`), h("td", null, d)))));
  sec.append(io);
  return sec;
}
