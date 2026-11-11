import { request } from "./bridge.js";
import { $ } from "./dom.js";
import { icon } from "./icons.js";
import { store, setEngine, on } from "./store.js";
import { run } from "./actions.js";
import { openTotalMix } from "./totalmix.js";

let drivers = [];
let ready = false;

function fill(select, options, current) {
  select.replaceChildren();
  const list = [...options];
  if (!list.some((o) => o.value === current)) list.push({ value: current, label: `${current}（一覧にありません）` });
  for (const o of list) {
    const opt = document.createElement("option");
    opt.value = o.value;
    opt.textContent = o.label;
    select.append(opt);
  }
  select.value = current;
}

function currentDriver() {
  return drivers.find((d) => d.name === $("#au-driver").value);
}

function fillDevices(device) {
  const d = currentDriver();
  const opts = [{ value: "", label: "既定" }, ...(d?.devices || []).map((n) => ({ value: n, label: n }))];
  fill($("#au-device"), opts, device);
}

async function loadInfo(rate, buffer) {
  const d = currentDriver();
  let info = null;
  if (d) info = await run(() => request("getDeviceInfo", { driverIndex: d.index, device: $("#au-device").value }));
  fill($("#au-rate"), [{ value: "", label: "既定" }, ...(info?.sampleRates || []).map((n) => ({ value: String(n), label: `${n} Hz` }))], rate == null ? "" : String(rate));
  fill($("#au-buffer"), [{ value: "", label: "既定" }, ...(info?.bufferSizes || []).map((n) => ({ value: String(n), label: `${n} samples` }))], buffer == null ? "" : String(buffer));
}

const ROUTING = [
  ["#au-in-l", "inputLeft", "input"],
  ["#au-in-r", "inputRight", "input"],
  ["#au-out-l", "outputLeft", "output"],
  ["#au-out-r", "outputRight", "output"],
];

// 「3: Analog 3」のように番号とドライバのチャンネル名を出す。TotalMix の名前が別にあれば「 — 名前」を足す。
// ASIO の出力は TotalMix の Playback（再生）チャンネルに当たる
function channelLabel(kind, i) {
  const e = store.engine || {};
  const driverName = (kind === "input" ? e.inputChannelNames : e.outputChannelNames)?.[i - 1] || "";
  const tm = store.interfaceInfo;
  const tmName = ((kind === "input" ? tm?.inputs : tm?.playbacks) || [])[i - 1] || "";
  let label = driverName ? `${i}: ${driverName}` : String(i);
  if (tmName && tmName !== driverName) label += ` — ${tmName}`;
  return label;
}

function fillRouting() {
  const s = store.settings || {};
  const e = store.engine || {};
  const running = !!e.running;
  for (const [sel, key, kind] of ROUTING) {
    const n = running ? e[kind === "input" ? "inputChannels" : "outputChannels"] || 0 : 0;
    const cur = s[key] ?? 0;
    const opts = [{ value: "0", label: "なし" }];
    for (let i = 1; i <= n; i++) opts.push({ value: String(i), label: channelLabel(kind, i) });
    if (cur > n) opts.push({ value: String(cur), label: `${cur}（このデバイスにはありません）` });
    fill($(sel), opts, String(cur));
    $(sel).disabled = !running;
  }
  $("#routing-note").hidden = running;
}

async function applyRouting() {
  const args = {};
  for (const [sel, key] of ROUTING) args[key] = Number($(sel).value);
  const s = await run(() => request("setAudioRouting", args));
  if (s) store.settings = s;
  fillRouting();
}

function setError(msg) {
  const el = $("#audio-error");
  el.hidden = !msg;
  el.textContent = msg || "";
}

function syncOsc() {
  const on = $("#au-osc").checked;
  $("#au-udp").disabled = !on;
  $("#au-tcp").disabled = !on;
}

function init() {
  if (ready) return;
  ready = true;
  $("#audio-close").append(icon("x"));
  $("#audio-close").addEventListener("click", () => $("#audio-dialog").close());
  $("#au-driver").addEventListener("change", async () => {
    fillDevices("");
    await loadInfo(null, null);
  });
  $("#au-device").addEventListener("change", () => loadInfo($("#au-rate").value || null, $("#au-buffer").value || null));
  $("#au-osc").addEventListener("change", syncOsc);
  for (const [sel] of ROUTING) $(sel).addEventListener("change", applyRouting);
  $("#au-totalmix").addEventListener("click", openTotalMix);
  on("interface", () => { if ($("#audio-dialog").open) fillRouting(); });
  $("#audio-form").addEventListener("submit", apply);
}

async function apply(ev) {
  ev.preventDefault();
  const form = $("#audio-form");
  if (!form.reportValidity()) return;
  const btn = $("#audio-apply");
  const fields = $("#audio-fields");
  setError("");
  btn.disabled = true;
  btn.textContent = "適用中…";
  btn.setAttribute("aria-busy", "true");
  fields.disabled = true;
  const args = {
    driver: $("#au-driver").value,
    device: $("#au-device").value,
    sampleRate: $("#au-rate").value ? Number($("#au-rate").value) : null,
    bufferSize: $("#au-buffer").value ? Number($("#au-buffer").value) : null,
    oscEnabled: $("#au-osc").checked,
    oscTcpPort: Number($("#au-tcp").value),
    oscUdpPort: Number($("#au-udp").value),
    clientName: $("#au-client").value.trim(),
  };
  let result;
  try {
    result = await request("applyAudioSettings", args);
  } catch (e) {
    setError(e.message || String(e));
  }
  if (result) {
    setEngine(result);
    const s = await run(() => request("getState"));
    if (s) store.settings = s.settings;
    if (result.running && !result.lastError) $("#audio-dialog").close();
    else setError(result.lastError || "エンジンを開始できませんでした");
  }
  fields.disabled = false;
  fillRouting();
  btn.disabled = false;
  btn.textContent = "適用";
  btn.removeAttribute("aria-busy");
  syncOsc();
}

export async function openAudio() {
  init();
  const dlg = $("#audio-dialog");
  const s = store.settings || {};
  const e = store.engine || {};
  setError(e.running ? "" : e.lastError || "");
  dlg.showModal();
  drivers = (await run(() => request("listDrivers"))) || [];
  const driver = s.driver || e.driver || drivers[0]?.name || "";
  fill($("#au-driver"), drivers.map((d) => ({ value: d.name, label: d.name })), driver);
  fillDevices(s.device ?? e.device ?? "");
  $("#au-osc").checked = s.oscEnabled ?? e.osc?.enabled ?? true;
  $("#au-udp").value = s.oscUdpPort ?? e.osc?.udpPort ?? 22752;
  $("#au-tcp").value = s.oscTcpPort ?? e.osc?.tcpPort ?? 22752;
  $("#au-client").value = s.clientName || e.clientName || "Carla";
  syncOsc();
  fillRouting();
  await loadInfo(s.sampleRate ?? null, s.bufferSize ?? null);
}
