namespace CarlaHost.Core;

/// <summary>設定やキャッシュを置くフォルダ。旧名（CarlaHostController）のフォルダがあれば、初回に新しい名前へ移す。</summary>
public static class AppPaths
{
    public const string AppName = "Chainlet";
    public const string OldAppName = "CarlaHostController";

    /// <summary>%APPDATA%\Chainlet（設定）。</summary>
    public static string Roaming => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>%LOCALAPPDATA%\Chainlet（WebView2 のデータ、キャッシュ）。</summary>
    public static string Local => Resolve(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>
    /// root の下のアプリ用フォルダのパスを返す。新しい名前のフォルダが無く、旧名のフォルダがあれば名前を変える。
    /// 移せなかった場合（使用中など）は新しい名前のパスをそのまま返す（フォルダは呼び出し側が必要に応じて作る）。
    /// </summary>
    public static string Resolve(string root)
    {
        string dir = Path.Combine(root, AppName);
        string old = Path.Combine(root, OldAppName);
        try
        {
            if (!Directory.Exists(dir) && Directory.Exists(old)) Directory.Move(old, dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return dir;
    }
}
