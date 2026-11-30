import { request, on as onEvent } from "./bridge.js";
import { store, setPlugins, setEngine, emit, showError } from "./store.js";
import { initTopbar } from "./topbar.js";
import { initRack } from "./rack.js";
import { initDetail, onParameterChanged } from "./detail.js";
import { initMeters, onLevels } from "./meters.js";
import { syncTheme } from "./theme.js";
import { initMenu } from "./menu.js";
import { initAbout } from "./about.js";
import { initGuards } from "./guards.js";
import { $ } from "./dom.js";

initGuards();

onEvent("engineState", (e) => setEngine(e));
onEvent("pluginsChanged", (list) => setPlugins(list));
onEvent("parameterChanged", onParameterChanged);
onEvent("pluginStateChanged", (d) => {
  const p = store.plugins.find((x) => x.id === d.pluginId);
  if (!p) return;
  p.active = d.active;
  p.volume = d.volume;
  p.dryWet = d.dryWet;
  p.uiVisible = d.uiVisible;
  emit("pluginState");
});
onEvent("levels", onLevels);
onEvent("runtime", (d) => {
  store.runtime = d;
  emit("runtime");
});
onEvent("error", (d) => showError(d?.message || "不明なエラー"));

initTopbar();
initRack();
initDetail();
initMeters();
initMenu();
initAbout();

try {
  const s = await request("getState");
  store.settings = s.settings;
  $("#about-version").textContent = `Chainlet ${s.app.version}`;
  $("#about-source").textContent = s.app.sourceUrl;
  syncTheme();
  setEngine(s.engine);
  setPlugins(s.plugins);
} catch (e) {
  showError(e.message || String(e));
}
