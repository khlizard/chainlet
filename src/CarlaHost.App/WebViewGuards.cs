using CarlaHost.Core;
using Microsoft.Web.WebView2.Core;

namespace CarlaHost.App;

/// <summary>
/// WebView2 のブラウザとしての動作（右クリックメニュー、再読み込み、拡大、ほかのページへの移動など）を止める。
/// マウスの戻るボタンとドラッグは、ここでは止められないので wwwroot/js/guards.js で止める。
/// </summary>
internal sealed class WebViewGuards
{
#if DEBUG
    private const bool IsDebug = true;
#else
    private const bool IsDebug = false;
#endif

    /// <summary>index.html が無く、NavigateToString で案内を出しているか（そのときだけ data: への移動を通す）。</summary>
    public bool InlinePage { get; set; }

    /// <summary>最初のページへ移動する前に 1 回だけ呼ぶ。</summary>
    public void Apply(CoreWebView2 core)
    {
        var settings = core.Settings;
#if DEBUG
        settings.AreDevToolsEnabled = true;
#else
        settings.AreDevToolsEnabled = false;
        // Ctrl+N / Ctrl+O / Ctrl+S などをブラウザに取られず、画面のショートカットに届くようにする（F5 の再読み込みなども止まる）
        settings.AreBrowserAcceleratorKeysEnabled = false;
#endif
        // Ctrl+ホイール・Ctrl+±・ピンチで画面を拡大させない。タッチの横スワイプで戻る・進むをさせない
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        // リンクに乗ったときの URL を左下に出さない
        settings.IsStatusBarEnabled = false;
        // 入力欄に、前に入れた値の候補やパスワードの保存を出さない
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        // 画面とのやりとりは BRIDGE.md のメッセージだけ
        settings.AreHostObjectsAllowed = false;

        core.ContextMenuRequested += OnContextMenuRequested;
        core.NavigationStarting += OnNavigationStarting;
        // window.open や Ctrl+クリック・中クリックのリンクで、新しいウィンドウを開かせない
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
    }

    /// <summary>
    /// WebView2 標準の右クリックメニューを、文字の編集に使う項目だけに絞る。
    /// 入力欄でも選択した文字の上でもない場所では、メニューを出さない。
    /// </summary>
    private static void OnContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var target = e.ContextMenuTarget;
        var items = e.MenuItems;
        var names = items.Select(i => i.Kind == CoreWebView2ContextMenuItemKind.Separator ? null : i.Name).ToList();
        var keep = ContextMenuFilter.Keep(names, target.IsEditable || target.HasSelection, IsDebug);
        if (keep.Count == 0)
        {
            e.Handled = true; // 空のメニューは出さない
            return;
        }
        for (int i = items.Count - 1; i >= 0; i--)
            if (!keep.Contains(i)) items.RemoveAt(i);
    }

    /// <summary>
    /// 自分の画面以外へは移動させない。リンクのクリック、ファイルのドロップ（そのファイルへ移動する）、
    /// location の書き換えなどで画面が置き換わるのを止める。
    /// </summary>
    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!AppNavigation.IsAllowed(e.Uri, InlinePage)) e.Cancel = true;
    }
}
