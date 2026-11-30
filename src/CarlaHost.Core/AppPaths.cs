namespace CarlaHost.Core;

/// <summary>設定やキャッシュを置くフォルダ。旧名（CarlaHostController）のフォルダがあれば、初回に新しい名前へ移す。</summary>
public static class AppPaths
{
    public const string AppName = "Chainlet";
    public const string OldAppName = "CarlaHostController";

    // 1 回だけ決める。毎回決め直すと、最初の移動に失敗した後で新しいフォルダが作られ、旧フォルダの設定が使われなくなる
    private static readonly Lazy<string> s_roaming = new(() => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)));
    private static readonly Lazy<string> s_local = new(() => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

    /// <summary>%APPDATA%\Chainlet（設定）。</summary>
    public static string Roaming => s_roaming.Value;

    /// <summary>%LOCALAPPDATA%\Chainlet（WebView2 のデータ、キャッシュ）。</summary>
    public static string Local => s_local.Value;

    /// <summary>
    /// root の下のアプリ用フォルダのパスを返す。新しい名前のフォルダが無く、旧名のフォルダがあれば名前を変える。
    /// 移せなかった場合（中のファイルを使用中など）は、その回は旧名のフォルダを使う（設定を失わないため。次の起動でまた移す）。
    /// どちらも無ければ新しい名前のパスを返す（フォルダは呼び出し側が必要に応じて作る）。
    /// </summary>
    public static string Resolve(string root)
    {
        string dir = Path.Combine(root, AppName);
        string old = Path.Combine(root, OldAppName);
        if (Directory.Exists(dir) || !Directory.Exists(old)) return dir;
        try
        {
            Directory.Move(old, dir);
            return dir;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return old;
        }
    }
}
