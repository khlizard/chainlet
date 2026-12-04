import { h, iconButton } from "./dom.js";
import { t } from "./i18n.js";

// シグネチャ：OSC アドレスの等幅表示とコピー。コピーに失敗したら onCopyFailed を呼ぶ
export function oscLine(text, label, onCopyFailed) {
  let current = text;
  let timer = null;
  const code = h("code", { class: "osc-code" }, text);
  const status = h("span", { class: "copied", role: "status" });
  const btn = iconButton("copy", label, async () => {
    try {
      await navigator.clipboard.writeText(current);
    } catch {
      onCopyFailed();
      return;
    }
    status.textContent = t("osc.copied");
    clearTimeout(timer);
    timer = setTimeout(() => { status.textContent = ""; }, 1500);
  });
  const el = h("div", { class: "osc" }, code, btn, status);
  return {
    el,
    set(text) {
      if (text === current) return; // 同じなら DOM を書かない（描画のたびに全行で呼ばれる）
      current = text;
      code.textContent = text;
    },
  };
}

// 説明は描くときに訳す（キーは文字列リテラルで書く）
const METHODS = () => [
  ["set_parameter_value i f", t("osc.setParameter")],
  [`set_parameter_value/<${t("osc.index")}> f`, t("osc.setParameterSingle")],
  ["set_active i", t("osc.setActive")],
  ["toggle_active", t("osc.toggleActive")],
  [`toggle_parameter/<${t("osc.index")}>`, t("osc.toggleParameter")],
  ["set_volume f", t("detail.range", { min: 0, max: "1.27" })],
  ["set_drywet f", t("detail.range", { min: 0, max: 1 })],
  ["note_on i i i", t("osc.noteOn")],
  ["note_off i i", t("osc.noteOff")],
];

const IO_METHODS = () => [
  ["input/set_active i", t("osc.inputSetActive")],
  ["output/set_active i", t("osc.outputSetActive")],
  ["input/toggle_active", t("osc.inputToggle")],
  ["output/toggle_active", t("osc.outputToggle")],
];

// OSC の設定と主なアドレスの一覧（プラグインを選んでいないときの詳細欄）
export function oscPanel(e, client, onCopyFailed) {
  const sec = h("section", { class: "osc-panel", "aria-labelledby": "osc-h" }, h("h2", { id: "osc-h" }, t("osc.title")));
  if (!e?.osc?.enabled) {
    sec.append(h("p", { class: "muted" }, t("osc.disabled")));
    return sec;
  }
  const dl = h("dl", { class: "osc-grid" });
  dl.append(h("dt", null, "UDP URL"), h("dd", null, e.osc.urlUdp ? oscLine(e.osc.urlUdp, t("osc.copyUrl", { name: "UDP URL" }), onCopyFailed).el : t("osc.none")));
  dl.append(h("dt", null, "TCP URL"), h("dd", null, e.osc.urlTcp ? oscLine(e.osc.urlTcp, t("osc.copyUrl", { name: "TCP URL" }), onCopyFailed).el : t("osc.none")));
  dl.append(h("dt", null, t("osc.clientName")), h("dd", null, client));
  sec.append(dl);

  const table = h("table", { class: "cheat" },
    h("caption", { class: "visually-hidden" }, t("osc.methodsCaption")),
    h("thead", null, h("tr", null, h("th", { scope: "col" }, t("osc.address")), h("th", { scope: "col" }, t("osc.argsMeaning")))),
    h("tbody", null, METHODS().map(([m, d]) => h("tr", null, h("td", { class: "addr" }, `/${client}/<pluginId>/${m}`), h("td", null, d)))));
  sec.append(table);

  // ラック全体の入力・出力（OFF は無音）
  const io = h("table", { class: "cheat" },
    h("caption", { class: "visually-hidden" }, t("osc.ioCaption")),
    h("thead", null, h("tr", null, h("th", { scope: "col" }, t("osc.address")), h("th", { scope: "col" }, t("osc.action")))),
    h("tbody", null, IO_METHODS().map(([m, d]) => h("tr", null, h("td", { class: "addr" }, `/${client}/${m}`), h("td", null, d)))));
  sec.append(io);
  return sec;
}
