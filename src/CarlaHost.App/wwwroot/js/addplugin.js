import { request } from "./bridge.js";
import { h, $ } from "./dom.js";
import { icon } from "./icons.js";
import { store } from "./store.js";
import { run, applyAdded } from "./actions.js";

const TYPE_ORDER = ["VST3", "CLAP", "VST2"];
let files = [];
let loading = false;
let busy = false;
let ready = false;

function listEl() {
  return $("#add-list");
}

function renderList() {
  const box = listEl();
  box.replaceChildren();
  if (loading) {
    box.append(h("p", { class: "list-note", role: "status" }, "プラグインを検索中…（初回は VST3 の中身を読み取るため時間がかかります）"));
    return;
  }
  // 空白（全角を含む）で区切った語をすべて含むものを出す。各語は名前・メーカー・ファイル名のどれかに含まれればよい
  const terms = $("#add-search").value.toLowerCase().split(/\s+/).filter(Boolean);
  const shown = files.filter((f) => {
    const text = [f.name, f.vendor || "", f.path.split(/[\\/]/).pop() || ""].join("\n").toLowerCase();
    return terms.every((t) => text.includes(t));
  });
  if (!files.length) {
    box.append(h("p", { class: "list-note" }, "プラグインが見つかりません。下のフォルダ設定で検索先を追加してください。"));
    return;
  }
  if (!shown.length) {
    box.append(h("p", { class: "list-note" }, "該当するプラグインがありません。"));
    return;
  }
  const types = [...new Set([...TYPE_ORDER, ...shown.map((f) => f.type)])];
  for (const t of types) {
    const group = shown.filter((f) => f.type === t);
    if (!group.length) continue;
    box.append(h("h3", null, `${t}（${group.length}）`));
    for (const f of group) {
      box.append(h("button", { type: "button", class: "add-item", disabled: busy, onclick: () => addFile(f) },
        h("span", { class: "add-item-name" }, h("span", null, f.name), h("span", { class: "tag" }, f.type),
          f.vendor ? h("span", { class: "muted" }, f.vendor) : null),
        h("span", { class: "add-item-path" }, f.path)));
    }
  }
}

function renderFolders() {
  const ul = $("#folder-list");
  ul.replaceChildren();
  const folders = store.settings?.pluginFolders || [];
  if (!folders.length) ul.append(h("li", null, h("span", { class: "muted" }, "フォルダが設定されていません。")));
  folders.forEach((f) => {
    ul.append(h("li", null, h("span", { class: "path" }, f),
      h("button", { type: "button", class: "btn", "aria-label": `${f} を一覧から削除`, onclick: () => changeFolders(folders.filter((x) => x !== f)) }, "削除")));
  });
}

async function scan() {
  loading = true;
  renderList();
  const r = await run(() => request("listPluginFiles"));
  files = r || [];
  loading = false;
  renderList();
}

async function changeFolders(folders) {
  const s = await run(() => request("setPluginFolders", { folders }));
  if (s) {
    store.settings = s;
    renderFolders();
    await scan();
  }
}

async function addFile(f) {
  busy = true;
  renderList();
  const list = await run(() => request("addPlugin", { path: f.path, type: f.type, label: f.label ?? null }));
  busy = false;
  if (list && applyAdded(list)) $("#add-dialog").close();
  else renderList();
}

export function openAdd() {
  const dlg = $("#add-dialog");
  init();
  $("#add-search").value = "";
  renderFolders();
  dlg.showModal();
  $("#add-search").focus();
  scan();
}

function init() {
  if (ready) return;
  ready = true;
  $("#add-close").append(icon("x"));
  $("#add-close").addEventListener("click", () => $("#add-dialog").close());
  $("#add-search").addEventListener("input", renderList);
  $("#add-from-dialog").addEventListener("click", async () => {
    const list = await run(() => request("addPluginFromDialog"));
    if (list && applyAdded(list)) $("#add-dialog").close();
  });
  $("#folder-add").addEventListener("click", async () => {
    const dir = await run(() => request("browseFolder"));
    const cur = store.settings?.pluginFolders || [];
    if (dir && !cur.includes(dir)) await changeFolders([...cur, dir]);
  });
}
