import { h, $ } from "./dom.js";
import { icon } from "./icons.js";
import { t } from "./i18n.js";

// メインメニュー。ファイル操作・オーディオ設定・テーマ・言語・このアプリについて。受け身のビュー。
// 開くのはボタン（popovertarget）、外側クリック・Esc で閉じるのはポップオーバーに任せ、開閉の状態は Presenter に知らせる。
// 項目とショートカットは意図として Presenter に渡すだけ（受け付けるか、閉じるかは Presenter が決める）

// key は KeyboardEvent.key の小文字。label は表示、aria はスクリーンリーダー向け（aria-keyshortcuts の書式）
const SHORTCUTS = {
  new: { key: "n", shift: false, label: "Ctrl+N", aria: "Control+N" },
  open: { key: "o", shift: false, label: "Ctrl+O", aria: "Control+O" },
  save: { key: "s", shift: false, label: "Ctrl+S", aria: "Control+S" },
  saveAs: { key: "s", shift: true, label: "Ctrl+Shift+S", aria: "Control+Shift+S" },
};

// 表示名は描くときに訳す（キーは文字列リテラルで書く）
const THEMES = () => [["auto", t("menu.themeAuto")], ["light", t("menu.themeLight")], ["dark", t("menu.themeDark")]];
// 言語の名前は、どの言語の画面でもその言語で書く（読めない言語の画面からでも戻れるように）
const LANGUAGE_ITEMS = () => [["auto", t("menu.languageAuto")], ["ja", "日本語"], ["en", "English"]]; // i18n-ok

export function mountMenu(dispatch) {
  const m = $("#main-menu");
  const button = $("#menu-button");
  button.prepend(icon("menu"));
  let lastKey = null;

  const items = () => [...m.querySelectorAll('[role^="menuitem"]')];

  function moveFocus(delta, absolute) {
    const list = items();
    if (!list.length) return;
    const i = list.indexOf(document.activeElement);
    const next = absolute != null ? absolute : (i + delta + list.length) % list.length;
    list[(next + list.length) % list.length].focus();
  }

  // ボタンの真下（左端をそろえる）。画面の右端からはみ出す場合は右端に寄せる
  function place() {
    const r = button.getBoundingClientRect();
    m.style.top = `${r.bottom + 4}px`;
    m.style.left = `${Math.max(4, Math.min(r.left, window.innerWidth - m.offsetWidth - 4))}px`;
  }

  // 項目を選んだら、メニューを閉じてボタンにフォーカスを戻してから意図を送る（ダイアログを開く操作はダイアログへフォーカスが移る）
  function item(label, intent, { shortcut, disabled } = {}) {
    const sc = shortcut ? SHORTCUTS[shortcut] : null;
    return h("button", {
      type: "button", role: "menuitem", class: "menu-item", tabindex: "-1",
      "aria-disabled": disabled ? "true" : null,
      "aria-keyshortcuts": sc?.aria,
      onclick: () => {
        if (disabled) return;
        dispatch({ type: "closeMenu" });
        button.focus();
        dispatch(intent);
      },
    }, h("span", { class: "menu-check", "aria-hidden": "true" }), h("span", { class: "menu-label" }, label), sc && h("span", { class: "menu-key", "aria-hidden": "true" }, sc.label));
  }

  // テーマと言語はその場で切り替え、メニューは開いたままにする（違いを見比べられるように）
  function radioItem(label, checked, intent, lang) {
    return h("button", {
      type: "button", role: "menuitemradio", class: "menu-item", tabindex: "-1", lang,
      "aria-checked": checked ? "true" : "false",
      onclick: () => dispatch(intent),
    }, h("span", { class: "menu-check", "aria-hidden": "true" }, icon("check")), h("span", { class: "menu-label" }, label));
  }

  function build(busy, theme, language) {
    const focused = items().indexOf(document.activeElement);
    m.replaceChildren(
      item(t("menu.new"), { type: "file", name: "new" }, { shortcut: "new", disabled: busy }),
      item(t("menu.open"), { type: "file", name: "open" }, { shortcut: "open", disabled: busy }),
      item(t("menu.save"), { type: "file", name: "save" }, { shortcut: "save", disabled: busy }),
      item(t("menu.saveAs"), { type: "file", name: "saveAs" }, { shortcut: "saveAs", disabled: busy }),
      h("div", { role: "separator", class: "menu-sep" }),
      item(t("menu.audio"), { type: "openAudio" }, { disabled: busy }),
      h("div", { role: "group", "aria-labelledby": "menu-theme-h" },
        h("div", { class: "menu-heading", id: "menu-theme-h" }, t("menu.theme")),
        THEMES().map(([value, label]) => radioItem(label, theme === value, { type: "setTheme", theme: value })),
      ),
      h("div", { role: "group", "aria-labelledby": "menu-lang-h" },
        h("div", { class: "menu-heading", id: "menu-lang-h" }, t("menu.language")),
        LANGUAGE_ITEMS().map(([value, label]) => radioItem(label, language === value, { type: "setLanguage", language: value }, value === "auto" ? null : value)),
      ),
      h("div", { role: "separator", class: "menu-sep" }),
      item(t("menu.about"), { type: "openAbout" }),
    );
    if (focused >= 0) items()[focused]?.focus(); // テーマや言語を切り替えても、選んでいた項目にフォーカスを残す
  }

  m.addEventListener("toggle", (e) => {
    const open = e.newState === "open";
    button.setAttribute("aria-expanded", open ? "true" : "false");
    dispatch({ type: "menuToggled", open });
    if (open) {
      place();
      items()[0]?.focus();
    }
  });
  m.addEventListener("keydown", (e) => {
    switch (e.key) {
      case "ArrowDown": moveFocus(1); break;
      case "ArrowUp": moveFocus(-1); break;
      case "Home": moveFocus(0, 0); break;
      case "End": moveFocus(0, -1); break;
      case "Escape": dispatch({ type: "closeMenu" }); button.focus(); break;
      case "Tab": dispatch({ type: "closeMenu" }); return; // フォーカスは次の要素へ普通に進む
      default: return;
    }
    e.preventDefault();
  });
  // 窓の大きさが変わったら、開いているメニューをボタンの下に置き直す
  window.addEventListener("resize", () => {
    if (m.matches(":popover-open")) place();
  });
  // OS のメニューと違い、ほかのウィンドウ（プラグインの画面など）へ移っても勝手には閉じないので閉じる
  window.addEventListener("blur", () => dispatch({ type: "closeMenu" }));

  // ショートカット。ブラウザの動作（保存など）は止め、受け付けるか（ダイアログ中・処理中など）は Presenter が決める
  document.addEventListener("keydown", (e) => {
    if (!e.ctrlKey || e.altKey || e.metaKey || e.repeat) return;
    const key = e.key.toLowerCase();
    const name = Object.keys(SHORTCUTS).find((n) => SHORTCUTS[n].key === key && SHORTCUTS[n].shift === e.shiftKey);
    if (!name) return;
    e.preventDefault();
    dispatch({ type: "closeMenu" });
    dispatch({ type: "file", name });
  });

  return {
    render({ open, busy, theme, language, lang }) {
      const key = `${busy}|${theme}|${language}|${lang}`;
      if (key !== lastKey) {
        lastKey = key;
        build(busy, theme, language);
      }
      if (!open && m.matches(":popover-open")) m.hidePopover();
    },
  };
}
