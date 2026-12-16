namespace CarlaHost.Core;

/// <summary>
/// WebView2 標準の右クリックメニューから、残す項目を選ぶ。ブラウザ向けの項目（戻る・再読み込み・印刷・名前を付けて保存など）は出さない。
/// </summary>
public static class ContextMenuFilter
{
    private const string Inspect = "inspectElement";

    // 文字の編集に使う項目（CoreWebView2ContextMenuItem.Name）
    private static readonly HashSet<string> EditItems = new(StringComparer.Ordinal)
    {
        "undo", "redo", "cut", "copy", "paste", "pasteAndMatchStyle", "selectAll",
    };

    /// <summary>
    /// 残す項目の番号を、元の並びのまま返す。空ならメニューを出さない。
    /// </summary>
    /// <param name="items">メニューの項目。区切り線は null、ほかは項目の名前。</param>
    /// <param name="editing">入力欄の上か、選択した文字の上か。どちらでもなければ編集の項目も残さない。</param>
    /// <param name="allowInspect">「検証」（DevTools）を残すか。開発用のビルドだけ true にする。</param>
    public static List<int> Keep(IReadOnlyList<string?> items, bool editing, bool allowInspect)
    {
        var kept = new List<int>();
        int separator = -1; // 次に残す項目の前に置く区切り線。先頭・末尾・連続の区切り線は、ここで自然に落ちる
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not { } name)
            {
                if (kept.Count > 0 && separator < 0) separator = i;
                continue;
            }
            if (!(editing && EditItems.Contains(name)) && !(allowInspect && name == Inspect)) continue;
            if (separator >= 0) kept.Add(separator);
            separator = -1;
            kept.Add(i);
        }
        return kept;
    }
}
