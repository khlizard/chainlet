import { h, $, bindDialog, fillSelect } from "./dom.js";
import { t } from "./i18n.js";

// オーディオ設定のダイアログ。受け身のビュー。
// 選択肢（ドライバ・デバイス・レート・バッファ・入出力チャンネル）と初期値は Presenter が渡す。
// 入力中の値はこの画面が持ち、ドライバ・デバイスの変更と「適用」を意図として渡す

const ROUTING = [
  ["#au-in-l", "inputLeft"],
  ["#au-in-r", "inputRight"],
  ["#au-out-l", "outputLeft"],
  ["#au-out-r", "outputRight"],
];

export function mountAudio(dispatch) {
  const dlg = $("#audio-dialog");
  const setOpen = bindDialog(dlg, $("#audio-close"), dispatch, "audio");
  const driver = $("#au-driver");
  const device = $("#au-device");
  const rate = $("#au-rate");
  const buffer = $("#au-buffer");
  let lastForm = null;
  let lastVersion = -1;
  let lastRouting = null;
  let lastError = null;
  let lastLang = null;

  // OSC を切ったら、ポートなどの欄を触れないようにする（入力欄どうしの見た目の連動）
  function syncOsc() {
    const on = $("#au-osc").checked;
    $("#au-udp").disabled = !on;
    $("#au-tcp").disabled = !on;
    $("#au-osc-remote").disabled = !on;
  }

  driver.addEventListener("change", () => dispatch({ type: "audioDriver", driver: driver.value }));
  device.addEventListener("change", () => dispatch({ type: "audioDevice", device: device.value, rate: rate.value, buffer: buffer.value }));
  $("#au-osc").addEventListener("change", syncOsc);
  for (const [sel] of ROUTING) {
    $(sel).addEventListener("change", () => {
      const args = {};
      for (const [s, key] of ROUTING) args[key] = Number($(s).value);
      dispatch({ type: "audioRouting", args });
    });
  }
  $("#audio-form").addEventListener("submit", (ev) => {
    ev.preventDefault();
    if (!$("#audio-form").reportValidity()) return;
    dispatch({
      type: "audioApply",
      args: {
        driver: driver.value,
        device: device.value,
        sampleRate: rate.value ? Number(rate.value) : null,
        bufferSize: buffer.value ? Number(buffer.value) : null,
        oscEnabled: $("#au-osc").checked,
        oscTcpPort: Number($("#au-tcp").value),
        oscUdpPort: Number($("#au-udp").value),
        oscAllowRemote: $("#au-osc-remote").checked,
        clientName: $("#au-client").value.trim(),
      },
    });
  });

  return {
    render(p) {
      if (p.open && p.form) {
        // 開いたとき（新しいフォーム）だけ、入力欄に初期値を入れる。入力中の値を上書きしない
        if (p.form !== lastForm) {
          lastForm = p.form;
          $("#au-osc").checked = p.form.osc;
          $("#au-udp").value = p.form.udp;
          $("#au-tcp").value = p.form.tcp;
          $("#au-osc-remote").checked = p.form.remote;
          $("#au-client").value = p.form.client;
          lastVersion = -1;
        }
        // ドライバを変えた・レートとバッファの一覧が届いたときに、選択肢を入れ直す
        if (p.formVersion !== lastVersion || p.lang !== lastLang) {
          lastVersion = p.formVersion;
          fillSelect(driver, p.drivers, p.form.driver);
          fillSelect(device, p.devices, p.form.device);
          fillSelect(rate, p.rates, p.form.rate);
          fillSelect(buffer, p.buffers, p.form.buffer);
        }
      }
      const routingKey = JSON.stringify([p.lang, p.routing]);
      if (routingKey !== lastRouting) {
        lastRouting = routingKey;
        for (const [sel, key] of ROUTING) fillSelect($(sel), p.routing[key].options, p.routing[key].value);
      }
      for (const [sel] of ROUTING) $(sel).disabled = !p.routingEnabled;
      $("#routing-note").hidden = p.routingEnabled;

      $("#audio-fields").disabled = p.applying;
      const btn = $("#audio-apply");
      btn.disabled = !p.canApply || p.applying;
      btn.textContent = p.applying ? t("audio.applying") : t("audio.apply");
      if (p.applying) btn.setAttribute("aria-busy", "true");
      else btn.removeAttribute("aria-busy");
      const err = $("#audio-error");
      err.hidden = !p.error;
      if (p.error !== lastError || p.lang !== lastLang) {
        lastError = p.error;
        err.replaceChildren(...(p.error ? [h("span", { class: "form-error-label" }, t("audio.errorLabel")), p.error] : []));
      }
      lastLang = p.lang;
      if (!p.applying) syncOsc();

      setOpen(p.open);
    },
  };
}
