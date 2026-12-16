// ブラウザ単体で画面を確認するための仮ホスト。WebView2 内では読み込まれない。
const clamp = (v, lo, hi) => Math.min(hi, Math.max(lo, v));

function P(id, name, unit, min, max, def, extra = {}) {
  return { id, name, unit, text: "", value: def, min, max, def, step: (max - min) / 100, isBoolean: false, isInteger: false, isAutomatable: true, ...extra };
}

function fmtText(p) {
  if (p.isBoolean) return p.value > p.min ? "ON" : "OFF";
  if (p.isInteger) return String(Math.round(p.value));
  const d = p.unit === "Hz" ? 0 : 1;
  return `${p.value.toFixed(d)}${p.unit ? " " + p.unit : ""}`;
}

function makeEq() {
  const params = [
    P(0, "Low Gain", "dB", -12, 12, 0),
    P(1, "Low Freq", "Hz", 20, 500, 120),
    P(2, "Mid Gain", "dB", -12, 12, -6),
    P(3, "Mid Freq", "Hz", 200, 8000, 1000),
    P(4, "Q", "", 0.1, 10, 1),
    P(5, "High Gain", "dB", -12, 12, 3),
    P(6, "Mode", "", 0, 3, 1, { isInteger: true, step: 1 }),
    P(7, "Bypass", "", 0, 1, 0, { isBoolean: true, step: 1 }),
  ];
  return { name: "Fake EQ", label: "fake-eq", maker: "Example Audio", type: "VST3", filename: "C:\\Program Files\\Common Files\\VST3\\FakeEQ.vst3", hasCustomUi: false, uiVisible: false, active: true, volume: 1, dryWet: 1, parameters: params };
}

function makeReverb() {
  const params = [
    P(0, "Room Size", "%", 0, 100, 50),
    P(1, "Pre Delay", "ms", 0, 200, 20),
    P(2, "Decay", "ms", 100, 8000, 2400),
    P(3, "Damping", "%", 0, 100, 35),
    P(4, "Low Cut", "Hz", 20, 1000, 80),
    P(5, "Output", "dB", -24, 6, -3),
    P(6, "Freeze", "", 0, 1, 0, { isBoolean: true, step: 1 }),
    P(7, "Width", "%", 0, 100, 100),
  ];
  return { name: "Fake Reverb", label: "fake-reverb", maker: "Example Audio", type: "CLAP", filename: "C:\\Program Files\\Common Files\\CLAP\\FakeReverb.clap", hasCustomUi: true, uiVisible: false, active: true, volume: 1, dryWet: 0.3, parameters: params };
}

function makeGeneric(name, type, path) {
  const params = [P(0, "Gain", "dB", -24, 24, 0), P(1, "Frequency", "Hz", 20, 20000, 1000), P(2, "Mix", "%", 0, 100, 100), P(3, "Enable", "", 0, 1, 1, { isBoolean: true, step: 1 })];
  return { name, label: name.toLowerCase(), maker: "Unknown", type, filename: path, hasCustomUi: true, uiVisible: false, active: true, volume: 1, dryWet: 1, parameters: params };
}

export function createMock(emit) {
  const settings = {
    driver: "WASAPI", device: "", sampleRate: 48000, bufferSize: 256,
    oscEnabled: true, oscTcpPort: 22752, oscUdpPort: 22752, oscAllowRemote: false, clientName: "Chainlet",
    pluginFolders: ["C:\\Program Files\\Common Files\\VST3", "C:\\Program Files\\Common Files\\CLAP"],
    lastProject: null,
    inputLeft: 1, inputRight: 2, outputLeft: 1, outputRight: 2,
    theme: "auto",
    language: "auto",
    checkForUpdates: true,
  };
  let projectPath = null;
  let modified = false;
  const rackActive = { input: true, output: true };
  let xruns = 3;
  let lastError = null;
  let running = true;
  let plugins = [makeEq(), makeReverb()];

  const drivers = [
    { index: 0, name: "WASAPI", devices: ["スピーカー (Realtek Audio)", "ヘッドホン (USB DAC)"] },
    { index: 1, name: "DirectSound", devices: ["プライマリ サウンド ドライバー", "スピーカー (Realtek Audio)"] },
    { index: 2, name: "ASIO", devices: ["ASIO4ALL v2", "FL Studio ASIO"] },
  ];

  function renumber() {
    plugins.forEach((p, i) => {
      p.id = i;
      p.parameters.forEach((q) => { q.text = fmtText(q); });
    });
  }
  renumber();

  function engine() {
    const on = settings.oscEnabled;
    return {
      running,
      driver: settings.driver,
      device: settings.device,
      sampleRate: running ? settings.sampleRate || 48000 : 0,
      bufferSize: running ? settings.bufferSize || 256 : 0,
      clientName: settings.clientName,
      osc: { enabled: on, tcpPort: settings.oscTcpPort, udpPort: settings.oscUdpPort, urlTcp: on ? `osc.tcp://127.0.0.1:${settings.oscTcpPort}/${settings.clientName}` : null, urlUdp: on ? `osc.udp://127.0.0.1:${settings.oscUdpPort}/${settings.clientName}` : null },
      projectPath,
      modified,
      inputActive: rackActive.input,
      outputActive: rackActive.output,
      lastError,
      inputChannels: running ? 8 : 0,
      outputChannels: running ? 8 : 0,
      starting: false,
      inputChannelNames: running ? ["Analog 1", "Analog 2", "Analog 3", "Analog 4", "SPDIF L", "SPDIF R", "ADAT 1", "ADAT 2"] : [],
      outputChannelNames: running ? ["Analog 1", "Analog 2", "Analog 3", "Analog 4", "Phones L", "Phones R", "ADAT 1", "ADAT 2"] : [],
    };
  }

  const clone = (x) => JSON.parse(JSON.stringify(x));
  const list = () => { renumber(); return clone(plugins); };
  const find = (id) => {
    const p = plugins[id];
    if (!p) throw new Error(`plugin not found: ${id}`);
    return p;
  };

  const files = () => settings.pluginFolders.flatMap((folder) => {
    const t = /clap/i.test(folder) ? "CLAP" : /vst2|vstplugins/i.test(folder) ? "VST2" : "VST3";
    const ext = t === "CLAP" ? ".clap" : t === "VST2" ? ".dll" : ".vst3";
    const plain = ["Fake EQ", "Fake Reverb", "Fake Compressor", "Fake Synth"].map((n) => ({ path: `${folder}\\${n.replace(" ", "")}${ext}`, name: n, type: t, folder }));
    if (t !== "VST3") return plain;
    // 1 つの VST3 ファイルに複数のプラグインが入っている例（WaveShell など）
    const shell = `${folder}\\WaveShell1-VST3 16.7_x64.vst3`;
    const waves = [["Clarity Vx Pro", "0x5653544D,0x56585043,0x436C6172,0x69747920"], ["Fake Waves EQ", "0x5653544D,0x57455143,0x46616B65,0x20455120"], ["Fake Waves Comp", "0x5653544D,0x57434F4D,0x46616B65,0x436F6D70"]];
    return [...plain, ...waves.map(([name, label]) => ({ path: shell, name, type: t, folder, label, vendor: "Waves" }))];
  });

  const commands = {
    getState: () => ({ engine: engine(), settings: clone(settings), plugins: list(), app: { version: "0.0.0", sourceUrl: "https://github.com/tokage-works/chainlet" }, update }),
    // 本物のホストはこのあとウィンドウを閉じ、Velopack が更新して起動し直す
    applyUpdate: () => { if (!update) throw new Error("No new version is ready to install"); console.info("mock: applyUpdate", update.version); return null; },
    openDocument: () => null,
    openLink: ({ name }) => { console.info("mock: openLink", name); return null; },
    setMenu: () => null, // メインメニューはホストのもの。コンソールで mockMenu("audio")、mockMenu("theme", "dark") のように選ぶ
    setTheme: ({ theme }) => { settings.theme = theme; return clone(settings); },
    // 本物のホストと同じく、auto は表示言語（ここではブラウザの言語）から決める
    setLanguage: ({ language }) => {
      settings.language = language;
      const nav = (navigator.language || "").slice(0, 2).toLowerCase();
      const resolved = language === "auto" ? (nav === "ja" ? "ja" : "en") : language;
      return { settings: clone(settings), language: resolved };
    },
    setRackActive: ({ target, active }) => { rackActive[target] = !!active; return null; },
    clearXruns: () => { xruns = 0; return null; },
    listDrivers: () => clone(drivers),
    getDeviceInfo: ({ driverIndex }) => {
      // ASIO は調べるのに時間がかかる（応答の追い越しを確かめるため）
      if (driverIndex === 2) return new Promise((r) => setTimeout(() => r({ bufferSizes: [64, 128, 256], sampleRates: [44100, 48000] }), 400));
      return { bufferSizes: [64, 128, 256, 512, 1024], sampleRates: [44100, 48000, 96000] };
    },
    applyAudioSettings: (a) => {
      Object.assign(settings, { driver: a.driver, device: a.device, sampleRate: a.sampleRate, bufferSize: a.bufferSize, oscEnabled: a.oscEnabled, oscTcpPort: a.oscTcpPort, oscUdpPort: a.oscUdpPort, oscAllowRemote: a.oscAllowRemote, clientName: a.clientName });
      if (a.driver === "ASIO" && !a.device) {
        running = false;
        lastError = "ASIO needs a device (mock)";
      } else {
        running = true;
        lastError = null;
      }
      const e = engine();
      setTimeout(() => emit("engineState", e), 0);
      return e;
    },
    setAudioRouting: ({ inputLeft, inputRight, outputLeft, outputRight }) => {
      if ([inputLeft, inputRight, outputLeft, outputRight].some((v) => !Number.isInteger(v) || v < 0)) throw new Error("must be 0 or more (mock)");
      Object.assign(settings, { inputLeft, inputRight, outputLeft, outputRight });
      return clone(settings);
    },
    listPluginFiles: () => files(),
    setPluginFolders: ({ folders }) => { settings.pluginFolders = [...folders]; return clone(settings); },
    browseFolder: () => (settings.pluginFolders.includes("D:\\Plugins\\VST2") ? "D:\\Plugins\\Extra" : "D:\\Plugins\\VST2"),
    addPlugin: ({ path, type, label }) => {
      const hit = label ? files().find((f) => f.path === path && f.label === label) : null;
      const name = hit ? hit.name : path.split(/[\\/]/).pop().replace(/\.[^.]+$/, "");
      plugins.push(makeGeneric(name, type, path));
      return list();
    },
    addPluginFromDialog: () => { plugins.push(makeGeneric("Chosen Plugin", "VST3", "D:\\Plugins\\Chosen.vst3")); return list(); },
    removePlugin: ({ pluginId }) => { find(pluginId); plugins.splice(pluginId, 1); return list(); },
    movePlugin: ({ pluginId, toIndex }) => {
      const [p] = plugins.splice(pluginId, 1);
      plugins.splice(clamp(toIndex, 0, plugins.length), 0, p);
      return list();
    },
    setParameter: ({ pluginId, paramId, value }) => {
      const q = find(pluginId).parameters.find((x) => x.id === paramId);
      if (!q) throw new Error("parameter not found (mock)");
      q.value = clamp(value, q.min, q.max);
      q.text = fmtText(q);
      return { text: q.text };
    },
    setActive: ({ pluginId, active }) => { find(pluginId).active = !!active; },
    setVolume: ({ pluginId, value }) => { find(pluginId).volume = value; },
    setDryWet: ({ pluginId, value }) => { find(pluginId).dryWet = value; },
    showPluginUi: ({ pluginId, show }) => { find(pluginId).uiVisible = !!show; },
    saveProject: ({ saveAs }) => {
      if (saveAs || !projectPath) projectPath = "D:\\Projects\\demo-rack.chainlet";
      return projectPath;
    },
    openProject: () => { projectPath = "D:\\Projects\\opened.chainlet"; plugins = [makeReverb(), makeEq()]; return { engine: engine(), plugins: list(), settings: clone(settings) }; },
    newProject: () => { plugins = []; projectPath = null; return list(); },
  };

  // 音量ゲージ用の擬似的な値（約 25 回/秒）
  let phase = 0;
  setInterval(() => {
    if (!running) return;
    phase += 0.12;
    const v = (k) => Math.abs(Math.sin(phase + k)) * 0.6 + 0.05;
    const gi = rackActive.input ? 1 : 0, go = rackActive.output ? 1 : 0;
    emit("levels", {
      rack: [v(0) * gi, v(0.3) * gi, v(1) * go, v(1.3) * go],
      plugins: plugins.map((p, i) => (p.active ? [v(i + 2), v(i + 2.3)] : [0, 0])),
    });
  }, 40);

  // 新しい版（URL に ?update を付けたときだけ、少し後にダウンロードが終わったことにする）
  let update = null;
  if (new URLSearchParams(location.search).has("update")) setTimeout(() => { update = { version: "9.9.9" }; emit("updateReady", update); }, 1500);

  // 負荷と音切れ（約 1 秒ごと）
  setInterval(() => { if (running) emit("runtime", { load: 8 + Math.round(Math.abs(Math.sin(phase)) * 6), xruns }); }, 1000);

  // 本物のホストと同じく、ラックが変わる操作の少し後に pluginsChanged を送る（応答とイベントの順番を確かめるため）
  const RACK_CHANGING = new Set(["addPlugin", "addPluginFromDialog", "removePlugin", "movePlugin", "openProject", "newProject"]);

  // 変更を加える操作（プロジェクトに保存される内容が変わるもの）
  const MODIFYING = new Set(["addPlugin", "addPluginFromDialog", "removePlugin", "movePlugin", "setParameter", "setActive", "setVolume", "setDryWet", "setAudioRouting", "applyAudioSettings"]);

  window.mockMenu = (command, value = null) => emit("menu", { command, value });

  return {
    async handle(msg) {
      try {
        const fn = commands[msg.cmd];
        if (!fn) throw new Error(`unknown command (mock): ${msg.cmd}`);
        const result = await fn(msg.args || {});
        if (RACK_CHANGING.has(msg.cmd) && result !== null) setTimeout(() => emit("pluginsChanged", list()), 20);
        if (MODIFYING.has(msg.cmd) && !modified) { modified = true; emit("engineState", engine()); }
        if (["saveProject", "openProject", "newProject"].includes(msg.cmd) && result !== null) modified = false;
        return { type: "reply", id: msg.id, ok: true, result: result === undefined ? null : result };
      } catch (e) {
        return { type: "reply", id: msg.id, ok: false, error: e.message };
      }
    },
  };
}
