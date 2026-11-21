import { request } from "./bridge.js";
import { $ } from "./dom.js";
import { icon } from "./icons.js";
import { run } from "./actions.js";

// 「このアプリについて」（版数・ライセンス）。版数とソースの場所は app.js が getState の結果で入れる
export function openAbout() {
  $("#about-dialog").showModal();
}

export function initAbout() {
  $("#about-close").append(icon("x"));
  $("#about-close").addEventListener("click", () => $("#about-dialog").close());
  $("#about-license").addEventListener("click", () => run(() => request("openDocument", { name: "license" })));
  $("#about-notices").addEventListener("click", () => run(() => request("openDocument", { name: "notices" })));
}
