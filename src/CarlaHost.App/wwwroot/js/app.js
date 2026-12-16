// 画面の入口。文言を読み込み、ビューを取り付け、ルートの Presenter に渡すだけ（状態と操作の判断はすべて presenter.js）
import { initGuards } from "./guards.js";
import { loadLanguage, initialLanguage, applyStatic } from "./i18n.js";
import { startPresenter, dispatch } from "./presenter.js";
import { mountTopbar } from "./topbar.js";
import { mountRack } from "./rack.js";
import { mountDetail } from "./detail.js";
import { initShortcuts } from "./shortcuts.js";
import { mountAdd } from "./addplugin.js";
import { mountAudio } from "./audio.js";
import { mountAbout } from "./about.js";
import { mountMeters } from "./meters.js";

initGuards();
initShortcuts(dispatch);
// 文言を読んでからビューを作る（違う言語や空の画面が一瞬出ないように）
let lang = "en";
try {
  lang = await loadLanguage(initialLanguage());
} catch (e) {
  console.error(e); // 文言が読めなくても操作はできるように、キーのまま出す
}
applyStatic(document);
startPresenter({
  topbar: mountTopbar(dispatch),
  rack: mountRack(dispatch),
  detail: mountDetail(dispatch),
  add: mountAdd(dispatch),
  audio: mountAudio(dispatch),
  about: mountAbout(dispatch),
  meters: mountMeters(),
}, lang);
