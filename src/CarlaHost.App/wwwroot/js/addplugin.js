import { h, $, bindDialog } from "./dom.js";
import { t, tn } from "./i18n.js";

// 「プラグインを追加」のダイアログ。受け身のビュー。
// 一覧・絞り込みの結果・フォルダは Presenter が作って渡す。押された項目は意図として渡すだけ
// （処理中に押されたものは Presenter が受け付けない。ボタンを無効にするとフォーカスが外れるので、無効にはしない）

export function mountAdd(dispatch) {
  const dlg = $("#add-dialog");
  const search = $("#add-search");
  const list = $("#add-list");
  const status = $("#add-status");
  const folderList = $("#folder-list");
  const setOpen = bindDialog(dlg, $("#add-close"), dispatch, "add");
  let wasOpen = false;
  let lastList = null;
  let lastFolders = null;

  search.addEventListener("input", () => dispatch({ type: "addQuery", text: search.value }));
  $("#add-from-dialog").addEventListener("click", () => dispatch({ type: "addFromDialog" }));
  $("#folder-add").addEventListener("click", () => dispatch({ type: "addFolder" }));

  function renderList({ loading, total, groups }) {
    list.replaceChildren();
    if (loading) {
      list.append(h("p", { class: "list-note" }, t("add.scanning")));
      return;
    }
    if (!total) {
      list.append(h("p", { class: "list-note" }, t("add.noneFound")));
      return;
    }
    if (!groups.length) {
      list.append(h("p", { class: "list-note" }, t("add.noMatch")));
      return;
    }
    for (const g of groups) {
      list.append(h("h3", null, t("add.group", { type: g.type, count: g.files.length })));
      for (const f of g.files) {
        list.append(h("button", { type: "button", class: "add-item", onclick: () => dispatch({ type: "addFile", file: f }) },
          h("span", { class: "add-item-name" }, h("span", null, f.name), h("span", { class: "tag" }, f.type),
            f.vendor ? h("span", { class: "muted" }, f.vendor) : null),
          h("span", { class: "add-item-path" }, f.path)));
      }
    }
  }

  function renderFolders(folders) {
    folderList.replaceChildren();
    if (!folders.length) folderList.append(h("li", null, h("span", { class: "muted" }, t("add.noFolders"))));
    for (const f of folders) {
      folderList.append(h("li", null, h("span", { class: "path" }, f),
        h("button", { type: "button", class: "btn", "aria-label": t("add.removeFolderAria", { path: f }), onclick: () => dispatch({ type: "removeFolder", path: f }) }, t("add.removeFolder"))));
    }
  }

  return {
    render(props) {
      const { open, loading, busy, total, count, groups, folders, lang } = props;
      if (open && !wasOpen) search.value = "";
      if (open) {
        // 絞り込みのたびに一覧を読み上げさせないよう、件数だけを status で知らせる
        status.textContent = busy ? t("add.busy") : loading ? t("add.searching") : total ? tn("add.count", count) : "";
        if (groups !== lastList?.groups || loading !== lastList?.loading || total !== lastList?.total || lang !== lastList?.lang) {
          lastList = { groups, loading, total, lang };
          renderList(props);
        }
        if (folders !== lastFolders?.folders || lang !== lastFolders?.lang) {
          lastFolders = { folders, lang };
          renderFolders(folders);
        }
      }
      setOpen(open);
      if (open && !wasOpen) search.focus();
      wasOpen = open;
    },
  };
}
