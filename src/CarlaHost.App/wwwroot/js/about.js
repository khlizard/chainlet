import { $, bindDialog } from "./dom.js";

// 「このアプリについて」（版数・ライセンス）。受け身のビュー
export function mountAbout(dispatch) {
  const setOpen = bindDialog($("#about-dialog"), $("#about-close"), dispatch, "about");
  $("#about-license").addEventListener("click", () => dispatch({ type: "openDocument", name: "license" }));
  $("#about-notices").addEventListener("click", () => dispatch({ type: "openDocument", name: "notices" }));
  return {
    render({ open, version, sourceUrl }) {
      $("#about-version").textContent = version ? `Chainlet ${version}` : "";
      $("#about-source").textContent = sourceUrl;
      setOpen(open);
    },
  };
}
