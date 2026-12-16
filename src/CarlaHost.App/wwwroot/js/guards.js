// ブラウザとしての動作のうち、ホスト（WebView2 の設定）では止められないマウスとドラッグの動作を止める。
// キー（F5・Ctrl+P など）は release ではホスト側で止めている（WebViewGuards.cs の AreBrowserAcceleratorKeysEnabled）。

const isTextField = (t) => t instanceof HTMLInputElement || t instanceof HTMLTextAreaElement;

export function initGuards() {
  // マウスの戻る・進むボタン（3・4）。中ボタン（1）は自動スクロールを始めるので止める
  const onMouse = (e) => {
    if (e.button === 3 || e.button === 4 || (e.type === "mousedown" && e.button === 1)) e.preventDefault();
  };
  window.addEventListener("mousedown", onMouse, true);
  window.addEventListener("mouseup", onMouse, true);

  // 文字や要素をドラッグで持ち出させない（入力欄の中の文字の移動は残す）
  window.addEventListener("dragstart", (e) => {
    if (!isTextField(e.target)) e.preventDefault();
  }, true);
}
