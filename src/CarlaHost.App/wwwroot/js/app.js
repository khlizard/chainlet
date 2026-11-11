import { request, on as onEvent } from "./bridge.js";
import { store, setPlugins, setEngine, emit, showError } from "./store.js";
import { initTopbar } from "./topbar.js";
import { initRack } from "./rack.js";
import { initDetail, onParameterChanged } from "./detail.js";
import { initMeters, onLevels } from "./meters.js";
import { initTheme, syncTheme } from "./theme.js";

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
onEvent("error", (d) => showError(d?.message || "不明なエラー"));
onEvent("interfaceInfo", (d) => {
  store.interfaceInfo = d;
  emit("interface");
});

initTopbar();
initRack();
initDetail();
initMeters();
initTheme();

try {
  const s = await request("getState");
  store.settings = s.settings;
  store.interfaceInfo = s.interfaceInfo;
  syncTheme();
  setEngine(s.engine);
  setPlugins(s.plugins);
} catch (e) {
  showError(e.message || String(e));
}
