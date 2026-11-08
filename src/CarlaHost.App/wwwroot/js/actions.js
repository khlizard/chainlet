import { request } from "./bridge.js";
import { store, emit, select, setPlugins, showError } from "./store.js";

export async function run(fn) {
  try {
    return await fn();
  } catch (e) {
    showError(e?.message || String(e));
    return undefined;
  }
}

export function movePlugin(id, toIndex) {
  return run(async () => {
    const list = await request("movePlugin", { pluginId: id, toIndex });
    const sel = store.selectedId;
    if (sel != null) {
      if (sel === id) store.selectedId = toIndex;
      else if (id < sel && sel <= toIndex) store.selectedId = sel - 1;
      else if (toIndex <= sel && sel < id) store.selectedId = sel + 1;
    }
    store.pendingFocus = `${toIndex > id ? "down" : "up"}:${toIndex}`;
    setPlugins(list);
  });
}

export function removePlugin(id) {
  return run(async () => {
    const list = await request("removePlugin", { pluginId: id });
    if (store.selectedId === id) store.selectedId = null;
    else if (store.selectedId != null && store.selectedId > id) store.selectedId -= 1;
    store.confirmRemoveId = null;
    setPlugins(list);
  });
}

export function setActive(plugin, active) {
  return run(async () => {
    await request("setActive", { pluginId: plugin.id, active });
    plugin.active = active;
    emit("pluginState");
  });
}

export function showUi(plugin, show) {
  return run(async () => {
    await request("showPluginUi", { pluginId: plugin.id, show });
    plugin.uiVisible = show;
    emit("pluginState");
  });
}

// 追加系コマンドの返り値（Plugin[] | null）を反映し、増えた分の末尾を選択する
export function applyAdded(list) {
  if (!list) return false;
  const grew = list.length > store.plugins.length;
  setPlugins(list);
  if (grew) select(list[list.length - 1].id);
  return true;
}
