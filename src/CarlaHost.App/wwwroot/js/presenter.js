// ルートの Presenter。画面全体の状態を持つ唯一の場所で、状態機械として操作を一つずつ通す。
// - ビュー（topbar・rack・detail・addplugin・audio・about）は受け身。props で描き、ユーザーの操作を意図（intent）にして dispatch へ渡すだけ
// - ホストへの要求（bridge.request）とホストからのイベント（bridge.on）を扱うのはここだけ
// - 同時に走らせる操作は 1 つ（state.op）。実行中に来た操作の意図は捨てる（二重クリック、要求中のショートカットなど）
import { request, on as onHost } from "./bridge.js";
import { DEFAULT_CLIENT } from "./dom.js";
import { t, loadLanguage, applyStatic } from "./i18n.js";

const TYPE_ORDER = ["VST3", "CLAP", "VST2"];

// ラックの並び・ID を変えうる操作。実行中は、プラグインの ID を使う送信（つまみなど）を捨てる
const STRUCTURAL = new Set(["move", "remove", "add", "new", "open", "applyAudio"]);

const state = {
  engine: null,
  settings: null,
  plugins: [],
  runtime: null, // { load, xruns }
  app: null, // { version, sourceUrl }
  update: null, // { version }：ダウンロードを終えた新しい版（押すと入れて起動し直す）
  error: null,
  selected: null, // { id, key }：ID は位置なので、同じ位置のプラグインが入れ替わったら外すために key も持つ
  confirm: null, // { kind: "remove", id, key } | { kind: "discard", then: "new" | "open" | "update" }
  op: null, // 実行中の操作の名前
  rackGen: 0, // ラックの構造（並び）が変わるたびに増える。古い構造のまま作られたつまみの送信を捨てる
  dialog: null, // "add" | "audio" | "about"
  focus: null, // 次の描画でフォーカスを移す先（ビューの data-fk）
  add: { files: [], loading: false, query: "", seq: 0 },
  audio: { seq: 0, loadingDrivers: false, drivers: [], info: null, applying: false, error: "", form: null, formVersion: 0 },
  lang: "en", // 画面の言語（"ja" / "en"）。設定の "auto" はホストが決めた言語になっている
  langSeq: 0, // 言語の切り替えを続けて押したとき、最後のものだけを使う
};

let views = null;
let pendingPlugins = null; // 操作中に届いた pluginsChanged。操作の応答がラックを返さなかったときに使う
let renderQueued = false;
let lastEngineError = null;
let sentMenu = null; // ホストに最後に送ったメニューの状態

const keyOf = (p) => `${p.filename}\n${p.name}`;
const structureKey = (list) => list.map(keyOf).join("\u0000");
const findPlugin = (id) => state.plugins.find((p) => p.id === id) || null;

// 応答を待つ間にラックが入れ替わっていても、同じプラグインにだけ結果を書く
function samePlugin(p, fn) {
  const q = findPlugin(p.id);
  if (q && keyOf(q) === keyOf(p)) fn(q);
}
const message = (e) => e?.message || String(e);

function showError(text) {
  state.error = text;
  invalidate();
}

// ---- 描画 -----------------------------------------------------------------------

// 描画は次のフレームで 1 回にまとめる（ホストからのメッセージは 1 件ずつ別に届くので、マイクロタスクではまとまらない）
function invalidate() {
  if (renderQueued) return;
  renderQueued = true;
  requestAnimationFrame(render);
}

function render() {
  renderQueued = false;
  if (!views) return;
  const busy = state.op !== null;
  const starting = !state.engine || !!state.engine.starting;
  const selected = state.selected ? findPlugin(state.selected.id) : null;
  const focus = state.focus;
  state.focus = null;

  views.topbar.render({
    engine: state.engine,
    runtime: state.runtime,
    error: state.error,
    busy,
    discard: state.confirm?.kind === "discard" ? state.confirm.then : null,
    update: state.update?.version ?? null,
    focus,
    lang: state.lang,
  });
  views.rack.render({
    plugins: state.plugins,
    selectedId: selected?.id ?? null,
    confirmId: state.confirm?.kind === "remove" ? state.confirm.id : null,
    starting,
    focus,
    lang: state.lang,
  });
  views.detail.render({
    plugin: selected,
    rackGen: state.rackGen,
    hasPlugins: state.plugins.length > 0,
    engine: state.engine,
    client: state.engine?.clientName || DEFAULT_CLIENT,
    lang: state.lang,
  });
  sendMenu(busy);
  views.add.render(addProps(busy));
  views.audio.render(audioProps(busy));
  views.about.render({ open: state.dialog === "about", version: state.app?.version ?? "", sourceUrl: state.app?.sourceUrl ?? "", lang: state.lang });
  views.meters.refresh(state.engine?.running);
}

// メインメニューはホスト（MainMenu.cs）にある。選べるか・選択中の値が変わったときだけ送る
function sendMenu(busy) {
  const menu = {
    canOperate: !busy && !state.dialog,
    canAbout: !state.dialog,
    theme: state.settings?.theme || "auto",
    language: state.settings?.language || "auto",
  };
  const key = JSON.stringify([menu, state.lang]); // 言語が変わったら、ホストが文言を入れ直す
  if (key === sentMenu) return;
  sentMenu = key;
  request("setMenu", menu).catch((e) => showError(message(e)));
}

// プラグイン追加の一覧。絞り込みは、空白（全角を含む）で区切った語をすべて含むもの。各語は名前・メーカー・ファイル名のどれかに含まれればよい
let addMemo = { files: null, query: null, groups: [], count: 0 };
function addProps(busy) {
  const a = state.add;
  if (addMemo.files !== a.files || addMemo.query !== a.query) {
    const terms = a.query.toLowerCase().split(/\s+/).filter(Boolean);
    const shown = a.files.filter((f) => {
      const text = [f.name, f.vendor || "", f.path.split(/[\\/]/).pop() || ""].join("\n").toLowerCase();
      return terms.every((term) => text.includes(term));
    });
    const types = [...new Set([...TYPE_ORDER, ...shown.map((f) => f.type)])];
    const groups = types.map((type) => ({ type, files: shown.filter((f) => f.type === type) })).filter((g) => g.files.length);
    addMemo = { files: a.files, query: a.query, groups, count: shown.length };
  }
  return {
    open: state.dialog === "add",
    loading: a.loading,
    busy,
    total: a.files.length,
    count: addMemo.count,
    groups: addMemo.groups,
    folders: state.settings?.pluginFolders || [],
    lang: state.lang,
  };
}

function audioProps(busy) {
  const au = state.audio;
  const e = state.engine || {};
  const s = state.settings || {};
  const running = !!e.running;
  const channel = (kind, i) => {
    const name = (kind === "input" ? e.inputChannelNames : e.outputChannelNames)?.[i - 1] || "";
    return name ? `${i}: ${name}` : String(i);
  };
  const routing = {};
  for (const [key, kind] of [["inputLeft", "input"], ["inputRight", "input"], ["outputLeft", "output"], ["outputRight", "output"]]) {
    const n = running ? e[kind === "input" ? "inputChannels" : "outputChannels"] || 0 : 0;
    const cur = s[key] ?? 0;
    const options = [{ value: "0", label: t("audio.channelNone") }];
    for (let i = 1; i <= n; i++) options.push({ value: String(i), label: channel(kind, i) });
    if (cur > n) options.push({ value: String(cur), label: t("audio.channelMissing", { channel: cur }) });
    routing[key] = { options, value: String(cur) };
  }
  const f = au.form;
  const driver = au.drivers.find((d) => d.name === f?.driver);
  return {
    open: state.dialog === "audio",
    formVersion: au.formVersion,
    form: f,
    drivers: au.drivers.map((d) => ({ value: d.name, label: d.name })),
    devices: [{ value: "", label: t("audio.default") }, ...(driver?.devices || []).map((n) => ({ value: n, label: n }))],
    rates: [{ value: "", label: t("audio.default") }, ...(au.info?.sampleRates || []).map((n) => ({ value: String(n), label: `${n} Hz` }))],
    buffers: [{ value: "", label: t("audio.default") }, ...(au.info?.bufferSizes || []).map((n) => ({ value: String(n), label: `${n} samples` }))],
    routing,
    routingEnabled: running, // 処理中も無効にしない（フォーカスが外れる）。処理中の変更は受け付けない
    applying: au.applying,
    canApply: !busy && !au.loadingDrivers && au.drivers.length > 0,
    error: au.error,
    lang: state.lang,
  };
}

// ---- ホストからのイベント -------------------------------------------------------

function setEngine(engine) {
  const wasStarting = state.engine?.starting;
  state.engine = engine;
  if (engine && !engine.running && engine.lastError && engine.lastError !== lastEngineError) {
    lastEngineError = engine.lastError;
    state.error = t("error.engineNotStarted", { reason: engine.lastError });
  }
  if (engine?.running) lastEngineError = null;
  // 起動直後の getState に失敗していたら、起動が終わったところで取り直す
  if (wasStarting && engine && !engine.starting && !state.settings) loadState();
  invalidate();
}

function applyPlugins(list) {
  const before = structureKey(state.plugins);
  state.plugins = list || [];
  if (structureKey(state.plugins) !== before) state.rackGen++;
  // 同じ ID に別のプラグインが来ていたら（OSC での削除・並べ替えなど）、選択と削除の確認を外す
  const still = (ref) => {
    const p = ref && findPlugin(ref.id);
    return p && keyOf(p) === ref.key ? ref : null;
  };
  state.selected = still(state.selected);
  if (state.confirm?.kind === "remove") state.confirm = still(state.confirm);
  invalidate();
}

function onPluginsChanged(list) {
  if (state.op) pendingPlugins = list;
  else applyPlugins(list);
}

function onParameterChanged(d) {
  const p = findPlugin(d.pluginId)?.parameters?.find((q) => q.id === d.paramId);
  if (!p) return;
  p.value = d.value;
  if (d.text != null) p.text = d.text;
  invalidate();
}

function onPluginStateChanged(d) {
  const p = findPlugin(d.pluginId);
  if (!p) return;
  Object.assign(p, { active: d.active, volume: d.volume, dryWet: d.dryWet, uiVisible: d.uiVisible });
  invalidate();
}

async function loadState() {
  try {
    const s = await request("getState");
    state.settings = s.settings;
    state.app = s.app;
    state.update = s.update ?? null;
    setEngine(s.engine);
    applyPlugins(s.plugins);
  } catch (e) {
    showError(t("error.loadState", { reason: message(e) }));
  }
}

// メインメニューで選ばれた項目を意図に直す
function onMenu({ command, value }) {
  switch (command) {
    case "new": case "open": case "save": case "saveAs": dispatch({ type: "file", name: command }); break;
    case "audio": dispatch({ type: "openAudio" }); break;
    case "about": dispatch({ type: "openAbout" }); break;
    case "theme": dispatch({ type: "setTheme", theme: value }); break;
    case "language": dispatch({ type: "setLanguage", language: value }); break;
    default: console.error("unknown menu command", command);
  }
}

// ---- 操作 -----------------------------------------------------------------------

// 操作を 1 つだけ走らせる。fn がラック（Plugin[]）を反映したら true を返す
function runOp(name, fn) {
  if (state.op) return false;
  state.op = name;
  pendingPlugins = null;
  invalidate();
  (async () => {
    let applied = false;
    try {
      applied = (await fn()) === true;
    } catch (e) {
      showError(message(e));
    } finally {
      state.op = null;
      // 操作の間に届いたラックの変化は、操作の応答がラックを返さなかったときだけ使う（応答のほうが新しい）
      if (!applied && pendingPlugins) applyPlugins(pendingPlugins);
      pendingPlugins = null;
      invalidate();
    }
  })();
  return true;
}

function fileCommand(name) {
  if (state.op || state.dialog) return false;
  state.confirm = null;
  if (name === "save" || name === "saveAs") {
    return runOp("save", async () => {
      const path = await request("saveProject", { saveAs: name === "saveAs" });
      if (path) setEngine({ ...state.engine, projectPath: path, modified: false });
    });
  }
  // 新規・開くは、未保存の変更があれば捨ててよいかを先に聞く
  if (state.engine?.modified) {
    state.confirm = { kind: "discard", then: name };
    state.focus = "discard-go";
    invalidate();
    return true;
  }
  return name === "new" ? doNew() : doOpen();
}

function doNew() {
  return runOp("new", async () => {
    const list = await request("newProject");
    state.selected = null;
    applyPlugins(list);
    setEngine({ ...state.engine, projectPath: null, modified: false });
    return true;
  });
}

function doOpen() {
  return runOp("open", async () => {
    const r = await request("openProject");
    if (!r) return false;
    state.selected = null;
    if (r.settings) state.settings = r.settings; // .chainlet は音と OSC の設定も入れ替える
    if (r.engine) setEngine(r.engine);
    applyPlugins(r.plugins);
    return true;
  });
}

// 新しい版を入れて起動し直す。ホストがウィンドウを閉じるので、応答のあとは何もしない
function doUpdate() {
  return runOp("update", async () => {
    await request("applyUpdate");
  });
}

function move(id, dir) {
  const p = findPlugin(id);
  if (!p) return false;
  const toIndex = id + (dir === "up" ? -1 : 1);
  return runOp("move", async () => {
    const list = await request("movePlugin", { pluginId: id, toIndex });
    const sel = state.selected?.id;
    if (sel != null) {
      let next = sel;
      if (sel === id) next = toIndex;
      else if (id < sel && sel <= toIndex) next = sel - 1;
      else if (toIndex <= sel && sel < id) next = sel + 1;
      state.selected = { ...state.selected, id: next };
    }
    state.focus = `${dir}:${toIndex}`;
    applyPlugins(list);
    return true;
  });
}

function remove() {
  const c = state.confirm;
  if (c?.kind !== "remove") return false;
  const id = c.id;
  return runOp("remove", async () => {
    const list = await request("removePlugin", { pluginId: id });
    const sel = state.selected;
    if (sel?.id === id) state.selected = null;
    else if (sel && sel.id > id) state.selected = { ...sel, id: sel.id - 1 };
    state.confirm = null;
    // 消した行の次の行へ（無ければ「プラグインを追加」へ）フォーカスを移す
    state.focus = list.length ? `sel:${Math.min(id, list.length - 1)}` : "add";
    applyPlugins(list);
    return true;
  });
}

// 追加の応答（Plugin[] | null）を反映し、増えていたら末尾を選ぶ。count は要求を送った時点の数
function applyAdded(list, count) {
  if (!list) return false;
  applyPlugins(list);
  if (list.length > count) {
    const last = list[list.length - 1];
    state.selected = { id: last.id, key: keyOf(last) };
  }
  state.dialog = null;
  return true;
}

function pluginRequest(intent, cmd, args, after) {
  // 並びが変わった後に、前の並びで作ったつまみから届いた送信は、別のプラグインに届くので捨てる
  if (intent.gen !== state.rackGen || STRUCTURAL.has(state.op)) return false;
  const p = findPlugin(intent.id);
  if (!p) return false;
  const key = keyOf(p);
  request(cmd, { pluginId: intent.id, ...args }).then((r) => {
    const same = findPlugin(intent.id);
    if (same && keyOf(same) === key) {
      after(same, r);
      invalidate();
    }
  }, (e) => showError(message(e)));
  return true;
}

// ---- プラグイン追加のダイアログ -------------------------------------------------

async function scan() {
  const seq = ++state.add.seq;
  state.add.loading = true;
  invalidate();
  try {
    const files = await request("listPluginFiles");
    if (seq !== state.add.seq) return; // 後から始めた一覧の取得がある
    state.add.files = files || [];
  } catch (e) {
    if (seq === state.add.seq) showError(message(e));
  } finally {
    if (seq === state.add.seq) {
      state.add.loading = false;
      invalidate();
    }
  }
}

function changeFolders(folders) {
  return runOp("folders", async () => {
    const s = await request("setPluginFolders", { folders });
    if (s) state.settings = s;
    scan();
  });
}

// ---- オーディオ設定のダイアログ -------------------------------------------------

async function openAudio() {
  const au = state.audio;
  const seq = ++au.seq;
  const s = state.settings || {};
  const e = state.engine || {};
  state.dialog = "audio";
  au.error = e.running ? "" : e.lastError || "";
  au.loadingDrivers = true;
  au.info = null;
  invalidate();
  let drivers = [];
  try {
    drivers = (await request("listDrivers")) || [];
  } catch (err) {
    showError(message(err));
  }
  if (seq !== au.seq) return; // 閉じて開き直した
  au.drivers = drivers;
  au.loadingDrivers = false;
  au.form = {
    driver: s.driver || e.driver || drivers[0]?.name || "",
    device: s.device ?? e.device ?? "",
    rate: s.sampleRate == null ? "" : String(s.sampleRate),
    buffer: s.bufferSize == null ? "" : String(s.bufferSize),
    osc: s.oscEnabled ?? e.osc?.enabled ?? true,
    udp: s.oscUdpPort ?? e.osc?.udpPort ?? 22752,
    tcp: s.oscTcpPort ?? e.osc?.tcpPort ?? 22752,
    remote: !!s.oscAllowRemote,
    client: s.clientName || e.clientName || DEFAULT_CLIENT,
  };
  au.formVersion++;
  invalidate();
  loadInfo();
}

// 選んでいるドライバ・デバイスで使えるサンプルレートとバッファサイズを読む。続けて切り替えたときは、最後のものだけを使う
async function loadInfo() {
  const au = state.audio;
  const seq = ++au.seq;
  const driver = au.drivers.find((d) => d.name === au.form?.driver);
  au.info = null;
  if (!driver) return;
  try {
    const info = await request("getDeviceInfo", { driverIndex: driver.index, device: au.form.device });
    if (seq !== au.seq) return;
    au.info = info;
    au.formVersion++;
    invalidate();
  } catch (e) {
    if (seq === au.seq) showError(message(e));
  }
}

function applyAudio(args) {
  const au = state.audio;
  return runOp("applyAudio", async () => {
    au.applying = true;
    au.error = "";
    invalidate();
    try {
      const result = await request("applyAudioSettings", args);
      setEngine(result);
      const s = await request("getState");
      state.settings = s.settings;
      if (result.running && !result.lastError) state.dialog = null;
      else au.error = result.lastError || t("error.engineStartFailed");
    } catch (e) {
      au.error = message(e);
    } finally {
      au.applying = false;
    }
  });
}

// ---- 言語 -----------------------------------------------------------------------

// 設定を保存し（"auto" ならホストが Windows の表示言語から決める）、決まった言語の文言を読んでから全体を描き直す。
// 出ているエラーの文は、出したときの言語のまま
async function setLanguage(language) {
  const seq = ++state.langSeq;
  try {
    const r = await request("setLanguage", { language });
    if (seq !== state.langSeq) return;
    if (r?.settings) state.settings = r.settings;
    const lang = await loadLanguage(r?.language);
    if (seq !== state.langSeq) return;
    state.lang = lang;
    applyStatic(document);
    invalidate();
  } catch (e) {
    showError(message(e));
  }
}

// ---- 入口 -----------------------------------------------------------------------

/** ビューから届いた意図を、今の状態で受け付けるかを決めて実行する。受け付けたら true。 */
export function dispatch(intent) {
  switch (intent.type) {
    // ラック
    case "select":
      if (!findPlugin(intent.id) && intent.id !== null) return false;
      state.selected = intent.id === null ? null : { id: intent.id, key: keyOf(findPlugin(intent.id)) };
      invalidate();
      return true;
    case "toggleActive": {
      const p = findPlugin(intent.id);
      if (!p) return false;
      const active = !p.active;
      return runOp("toggleActive", async () => {
        await request("setActive", { pluginId: p.id, active });
        samePlugin(p, (q) => { q.active = active; });
      });
    }
    case "toggleUi": {
      const p = findPlugin(intent.id);
      if (!p) return false;
      const show = !p.uiVisible;
      return runOp("toggleUi", async () => {
        await request("showPluginUi", { pluginId: p.id, show });
        samePlugin(p, (q) => { q.uiVisible = show; });
      });
    }
    case "move":
      return move(intent.id, intent.dir);
    case "askRemove": {
      const p = findPlugin(intent.id);
      if (state.op || !p) return false;
      state.confirm = { kind: "remove", id: p.id, key: keyOf(p) };
      state.focus = `rm-go:${p.id}`;
      invalidate();
      return true;
    }
    case "confirmRemove":
      return remove();
    case "cancelConfirm": {
      const c = state.confirm;
      if (!c || state.op) return false;
      state.confirm = null;
      state.focus = c.kind === "remove" ? `rm:${c.id}` : null;
      invalidate();
      return true;
    }

    // つまみ（並びが変わった後の古い送信は捨てる）
    case "param":
      return pluginRequest(intent, "setParameter", { paramId: intent.paramId, value: intent.value }, (p, r) => {
        const q = p.parameters?.find((x) => x.id === intent.paramId);
        if (q) {
          q.value = intent.value;
          if (r?.text != null) q.text = r.text;
        }
      });
    case "volume":
      return pluginRequest(intent, "setVolume", { value: intent.value }, (p) => { p.volume = intent.value; });
    case "drywet":
      return pluginRequest(intent, "setDryWet", { value: intent.value }, (p) => { p.dryWet = intent.value; });

    // ファイル（メニュー・ショートカット・トップバー）
    case "file":
      return fileCommand(intent.name);
    case "confirmDiscard": {
      const c = state.confirm;
      if (c?.kind !== "discard" || state.op) return false;
      state.confirm = null;
      return c.then === "new" ? doNew() : c.then === "open" ? doOpen() : doUpdate();
    }
    case "applyUpdate":
      // 未保存の変更があれば、新規・開くと同じく捨ててよいかを先に聞く
      if (state.op || state.dialog || !state.update) return false;
      if (state.engine?.modified) {
        state.confirm = { kind: "discard", then: "update" };
        state.focus = "discard-go";
        invalidate();
        return true;
      }
      state.confirm = null;
      return doUpdate();

    // トップバー
    case "toggleIo": {
      const key = intent.target === "input" ? "inputActive" : "outputActive";
      if (!state.engine?.running) return false;
      const active = state.engine[key] === false;
      return runOp("io", async () => {
        await request("setRackActive", { target: intent.target, active });
        setEngine({ ...state.engine, [key]: active });
      });
    }
    case "clearXruns":
      request("clearXruns").then(() => {
        state.runtime = { ...state.runtime, xruns: 0 };
        invalidate();
      }, (e) => showError(message(e)));
      return true;
    case "showOsc":
      state.selected = null;
      invalidate();
      return true;
    case "dismissError":
      state.error = null;
      invalidate();
      return true;
    case "error":
      showError(intent.message);
      return true;

    // メニュー
    case "setLanguage":
      setLanguage(intent.language);
      return true;
    case "setTheme":
      request("setTheme", { theme: intent.theme }).then((s) => {
        if (s) state.settings = s;
        invalidate();
      }, (e) => showError(message(e)));
      return true;

    // ダイアログ
    case "openAdd":
      if (state.op || state.dialog) return false;
      state.dialog = "add";
      state.add.query = "";
      invalidate();
      scan();
      return true;
    case "openAudio":
      if (state.op || state.dialog) return false;
      openAudio();
      return true;
    case "openAbout":
      if (state.dialog) return false;
      state.dialog = "about";
      invalidate();
      return true;
    case "closeDialog":
      // 適用中・追加中に閉じると、結果（失敗の理由など）が見えなくなる
      if (state.dialog !== intent.name || state.op) {
        invalidate(); // 閉じられてしまった（Esc の二度押し）ダイアログを開き直す
        return false;
      }
      state.dialog = null;
      if (intent.name === "audio") state.audio.seq++; // 読み込み中の応答を捨てる
      invalidate();
      return true;
    case "openLink":
      request("openLink", { name: intent.name }).catch((e) => showError(message(e)));
      return true;
    case "openDocument":
      request("openDocument", { name: intent.name }).catch((e) => showError(message(e)));
      return true;

    // プラグイン追加
    case "addQuery":
      state.add.query = intent.text;
      invalidate();
      return true;
    case "addFile": {
      const count = state.plugins.length;
      const f = intent.file;
      return runOp("add", async () => applyAdded(await request("addPlugin", { path: f.path, type: f.type, label: f.label ?? null }), count));
    }
    case "addFromDialog": {
      const count = state.plugins.length;
      return runOp("add", async () => applyAdded(await request("addPluginFromDialog"), count));
    }
    case "addFolder":
      return runOp("browse", async () => {
        const dir = await request("browseFolder");
        const cur = state.settings?.pluginFolders || [];
        if (dir && !cur.includes(dir)) {
          const s = await request("setPluginFolders", { folders: [...cur, dir] });
          if (s) state.settings = s;
          scan();
        }
      });
    case "removeFolder":
      return changeFolders((state.settings?.pluginFolders || []).filter((x) => x !== intent.path));

    // オーディオ設定
    case "audioDriver":
      if (!state.audio.form || state.audio.applying) return false;
      Object.assign(state.audio.form, { driver: intent.driver, device: "", rate: "", buffer: "" });
      state.audio.formVersion++;
      invalidate();
      loadInfo();
      return true;
    case "audioDevice":
      if (!state.audio.form || state.audio.applying) return false;
      Object.assign(state.audio.form, { device: intent.device, rate: intent.rate, buffer: intent.buffer });
      loadInfo();
      return true;
    case "audioApply":
      return applyAudio(intent.args);
    case "audioRouting":
      return runOp("routing", async () => {
        const s = await request("setAudioRouting", intent.args);
        if (s) state.settings = s;
      });

    default:
      console.error("unknown intent", intent);
      return false;
  }
}

// ---- 開始 -----------------------------------------------------------------------

export function startPresenter(v, lang) {
  views = v;
  state.lang = lang;
  onHost("engineState", setEngine);
  onHost("pluginsChanged", onPluginsChanged);
  onHost("parameterChanged", onParameterChanged);
  onHost("pluginStateChanged", onPluginStateChanged);
  onHost("levels", (d) => views.meters.onLevels(d));
  onHost("runtime", (d) => {
    state.runtime = d;
    invalidate();
  });
  onHost("menu", onMenu);
  onHost("error", (d) => showError(d?.message || t("error.unknown")));
  onHost("updateReady", (d) => {
    state.update = d?.version ? { version: d.version } : null;
    invalidate();
  });
  render();
  loadState();
}
