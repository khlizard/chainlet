// 画面の入口。ビューを取り付け、ルートの Presenter に渡すだけ（状態と操作の判断はすべて presenter.js）
import { initGuards } from "./guards.js";
import { startPresenter, dispatch } from "./presenter.js";
import { mountTopbar } from "./topbar.js";
import { mountRack } from "./rack.js";
import { mountDetail } from "./detail.js";
import { mountMenu } from "./menu.js";
import { mountAdd } from "./addplugin.js";
import { mountAudio } from "./audio.js";
import { mountAbout } from "./about.js";
import { mountMeters } from "./meters.js";

initGuards();
startPresenter({
  topbar: mountTopbar(dispatch),
  rack: mountRack(dispatch),
  detail: mountDetail(dispatch),
  menu: mountMenu(dispatch),
  add: mountAdd(dispatch),
  audio: mountAudio(dispatch),
  about: mountAbout(dispatch),
  meters: mountMeters(),
});
