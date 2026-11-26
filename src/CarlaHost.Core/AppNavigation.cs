namespace CarlaHost.Core;

/// <summary>WebView2 の画面が移動してよい先の判定。画面は仮想ホストの https://carlahost.example/ だけに置く。</summary>
public static class AppNavigation
{
    /// <summary>wwwroot を割り当てる仮想ホスト名（予約ドメイン .example）。</summary>
    public const string Host = "carlahost.example";

    public const string StartUrl = "https://" + Host + "/index.html";

    /// <summary>
    /// 自分の画面の URI か。https で、ホストが <see cref="Host"/> と一致し（大文字小文字は区別しない）、
    /// ポートを指定していない（443 のまま）ものだけを認める。
    /// </summary>
    public static bool IsAppUri(Uri uri) =>
        uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0;

    /// <summary>
    /// NavigationStarting に渡された URI へ移動してよいか。自分の画面と about:blank は通す。
    /// inlinePage が true（index.html が無く NavigateToString で案内を出すとき）は data: も通す。
    /// リンク・ファイルのドロップ（file:///）・外部サイトなど、それ以外はすべて止める。
    /// </summary>
    public static bool IsAllowed(string uri, bool inlinePage)
    {
        if (string.Equals(uri, "about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        if (inlinePage && uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return true;
        return Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && IsAppUri(parsed);
    }
}
