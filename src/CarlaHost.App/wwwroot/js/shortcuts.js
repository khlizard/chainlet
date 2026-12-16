// ファイル操作のショートカット。メインメニューはホスト（MainMenu.cs）にあり、そこではキーの表示だけをする。
// キーは画面にフォーカスがあるので、ここで受ける。受け付けるか（ダイアログ中・処理中など）は Presenter が決める

// key は KeyboardEvent.key の小文字
const SHORTCUTS = [
  { name: "new", key: "n", shift: false },
  { name: "open", key: "o", shift: false },
  { name: "save", key: "s", shift: false },
  { name: "saveAs", key: "s", shift: true },
];

export function initShortcuts(dispatch) {
  document.addEventListener("keydown", (e) => {
    if (!e.ctrlKey || e.altKey || e.metaKey || e.repeat) return;
    const hit = SHORTCUTS.find((s) => s.key === e.key.toLowerCase() && s.shift === e.shiftKey);
    if (!hit) return;
    e.preventDefault(); // ブラウザの動作（保存など）を止める
    dispatch({ type: "file", name: hit.name });
  });
}
