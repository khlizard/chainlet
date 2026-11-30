import { h, $ } from "./dom.js";
import { icon } from "./icons.js";
import { fileCommands } from "./topbar.js";
import { openAudio } from "./audio.js";
import { openAbout } from "./about.js";
import { THEMES, currentTheme, setTheme, onThemeChange } from "./theme.js";

// メインメニュー。ファイル操作・オーディオ設定・テーマ・このアプリについて。
// 開閉と外側クリック・Esc で閉じる処理はポップオーバー（popover / popovertarget）に任せる。

// key は KeyboardEvent.key の小文字。label は表示、aria はスクリーンリーダー向け（aria-keyshortcuts の書式）
const SHORTCUTS = {
  new: { key: "n", shift: false, label: "Ctrl+N", aria: "Control+N" },
  open: { key: "o", shift: false, label: "Ctrl+O", aria: "Control+O" },
  save: { key: "s", shift: false, label: "Ctrl+S", aria: "Control+S" },
  saveAs: { key: "s", shift: true, label: "Ctrl+Shift+S", aria: "Control+Shift+S" },
};

const COMMANDS = {
  new: () => fileCommands.newProject(),
  open: () => fileCommands.openProject(),
  save: () => fileCommands.save(),
  saveAs: () => fileCommands.saveAs(),
};

const menu = () => $("#main-menu");
const button = () => $("#menu-button");

function close() {
  if (menu().matches(":popover-open")) menu().hidePopover();
}

// 項目を選んだら、メニューを閉じてボタンにフォーカスを戻してから実行する（ダイアログを開く操作はダイアログへフォーカスが移る）
function item(label, action, { shortcut, disabled } = {}) {
  const sc = shortcut ? SHORTCUTS[shortcut] : null;
  return h("button", {
    type: "button", role: "menuitem", class: "menu-item", tabindex: "-1",
    "aria-disabled": disabled ? "true" : null,
    "aria-keyshortcuts": sc?.aria,
    onclick: () => {
      if (disabled) return;
      close();
      button().focus();
      action();
    },
  }, h("span", { class: "menu-check", "aria-hidden": "true" }), h("span", { class: "menu-label" }, label), sc && h("span", { class: "menu-key", "aria-hidden": "true" }, sc.label));
}

// テーマはその場で切り替え、メニューは開いたままにする（違いを見比べられるように）
function themeItem(value, label) {
  return h("button", {
    type: "button", role: "menuitemradio", class: "menu-item", tabindex: "-1",
    "data-theme": value,
    "aria-checked": currentTheme() === value ? "true" : "false",
    onclick: () => setTheme(value),
  }, h("span", { class: "menu-check", "aria-hidden": "true" }, icon("check")), h("span", { class: "menu-label" }, label));
}

function render() {
  const busy = fileCommands.isBusy();
  menu().replaceChildren(
    item("新規", COMMANDS.new, { shortcut: "new", disabled: busy }),
    item("開く…", COMMANDS.open, { shortcut: "open", disabled: busy }),
    item("保存", COMMANDS.save, { shortcut: "save", disabled: busy }),
    item("名前を付けて保存…", COMMANDS.saveAs, { shortcut: "saveAs", disabled: busy }),
    h("div", { role: "separator", class: "menu-sep" }),
    item("オーディオ設定…", () => openAudio()),
    h("div", { role: "group", "aria-labelledby": "menu-theme-h" },
      h("div", { class: "menu-heading", id: "menu-theme-h" }, "テーマ"),
      THEMES.map(([value, label]) => themeItem(value, label)),
    ),
    h("div", { role: "separator", class: "menu-sep" }),
    item("このアプリについて…", () => openAbout()),
  );
}

function items() {
  return [...menu().querySelectorAll('[role^="menuitem"]')];
}

function moveFocus(delta, absolute) {
  const list = items();
  if (!list.length) return;
  const i = list.indexOf(document.activeElement);
  const next = absolute != null ? absolute : (i + delta + list.length) % list.length;
  list[(next + list.length) % list.length].focus();
}

// ボタンの真下（左端をそろえる）。画面の右端からはみ出す場合は右端に寄せる
function place() {
  const r = button().getBoundingClientRect();
  const m = menu();
  m.style.top = `${r.bottom + 4}px`;
  m.style.left = `${Math.max(4, Math.min(r.left, window.innerWidth - m.offsetWidth - 4))}px`;
}

function onMenuKey(e) {
  switch (e.key) {
    case "ArrowDown": moveFocus(1); break;
    case "ArrowUp": moveFocus(-1); break;
    case "Home": moveFocus(0, 0); break;
    case "End": moveFocus(0, -1); break;
    case "Escape": close(); button().focus(); break;
    case "Tab": close(); return; // フォーカスは次の要素へ普通に進む
    default: return;
  }
  e.preventDefault();
}

// ショートカット。ダイアログが開いている間と処理中は受け付けない
function onShortcut(e) {
  if (!e.ctrlKey || e.altKey || e.metaKey || e.repeat) return;
  const key = e.key.toLowerCase();
  const name = Object.keys(SHORTCUTS).find((n) => SHORTCUTS[n].key === key && SHORTCUTS[n].shift === e.shiftKey);
  if (!name) return;
  e.preventDefault();
  if (document.querySelector("dialog[open]") || fileCommands.isBusy()) return;
  close();
  COMMANDS[name]();
}

export function initMenu() {
  button().prepend(icon("menu"));
  const m = menu();
  m.addEventListener("beforetoggle", (e) => {
    if (e.newState === "open") render();
  });
  m.addEventListener("toggle", (e) => {
    const open = e.newState === "open";
    button().setAttribute("aria-expanded", open ? "true" : "false");
    if (open) {
      place();
      items()[0]?.focus();
    }
  });
  m.addEventListener("keydown", onMenuKey);
  // 窓の大きさが変わったら、開いているメニューをボタンの下に置き直す
  window.addEventListener("resize", () => {
    if (m.matches(":popover-open")) place();
  });
  // OS のメニューと違い、ほかのウィンドウ（プラグインの画面など）へ移っても勝手には閉じないので閉じる
  window.addEventListener("blur", close);
  document.addEventListener("keydown", onShortcut);
  onThemeChange((theme) => {
    for (const el of m.querySelectorAll("[data-theme]"))
      el.setAttribute("aria-checked", el.dataset.theme === theme ? "true" : "false");
  });
}
