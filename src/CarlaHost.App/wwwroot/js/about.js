import { h, $, bindDialog } from "./dom.js";
import { tParts } from "./i18n.js";

// 「このアプリについて」（版数・制作者のリンク・ライセンス）。受け身のビュー
export function mountAbout(dispatch) {
  const setOpen = bindDialog($("#about-dialog"), $("#about-close"), dispatch, "about");
  $("#about-license").addEventListener("click", () => dispatch({ type: "openDocument", name: "license" }));
  $("#about-notices").addEventListener("click", () => dispatch({ type: "openDocument", name: "notices" }));
  for (const name of ["site", "repository", "x", "booth"]) $(`#about-${name}`).addEventListener("click", () => dispatch({ type: "openLink", name }));
  let lastKey = null;
  return {
    render({ open, version, sourceUrl, lang }) {
      const key = JSON.stringify([version, sourceUrl, lang]);
      if (key !== lastKey) {
        lastKey = key;
        $("#about-version").textContent = version ? `Chainlet ${version}` : "";
        // URL だけを選んでコピーできるよう、別の要素にする
        $("#about-license-text").replaceChildren(...tParts("about.license", { source: h("span", { class: "selectable" }, sourceUrl) }));
      }
      setOpen(open);
    },
  };
}
