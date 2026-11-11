export const store = {
  engine: null,
  settings: null,
  plugins: [],
  selectedId: null,
  confirmRemoveId: null,
  error: null,
  pendingFocus: null,
  interfaceInfo: null, // TotalMix FX 連携の状態とチャンネル名（BRIDGE.md の InterfaceInfo）
};

const subs = {};

export function on(topic, fn) {
  (subs[topic] ||= []).push(fn);
}

export function emit(...topics) {
  for (const t of topics) for (const fn of subs[t] || []) fn();
}

export function selectedPlugin() {
  return store.plugins.find((p) => p.id === store.selectedId) || null;
}

export function setPlugins(list) {
  store.plugins = list || [];
  if (store.selectedId != null && !store.plugins.some((p) => p.id === store.selectedId)) store.selectedId = null;
  if (store.confirmRemoveId != null && !store.plugins.some((p) => p.id === store.confirmRemoveId)) store.confirmRemoveId = null;
  emit("plugins");
}

export function setEngine(engine) {
  store.engine = engine;
  emit("engine");
}

export function select(id) {
  store.selectedId = id;
  emit("selection");
}

export function showError(message) {
  store.error = message;
  emit("error");
}

export function clearError() {
  store.error = null;
  emit("error");
}
