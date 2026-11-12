using System.Globalization;
using System.Text;

namespace CarlaHost.Core;

/// <summary>
/// アプリのログ（%LOCALAPPDATA%\Chainlet\logs\chainlet.log）。1 行 1 件で追記する。
/// 書けなくてもアプリは止めない（ログのために落ちない）。
/// </summary>
public static class AppLog
{
    /// <summary>起動時にこの大きさを超えていたら、.old に回して新しく始める。</summary>
    public const long MaxBytes = 1024 * 1024;

    private static readonly object Gate = new();
    private static string? _path;

    /// <summary>ログフォルダ（Init の後に有効）。</summary>
    public static string? Directory { get; private set; }

    /// <summary>フォルダを作り、大きくなったログを回す。以降の Info / Error が dir\chainlet.log に書かれる。</summary>
    public static void Init(string dir)
    {
        lock (Gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(dir);
                Directory = dir;
                _path = Path.Combine(dir, "chainlet.log");
                Rotate(_path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _path = null;
            }
        }
    }

    /// <summary>path が MaxBytes を超えていたら path + ".old" に移す（前の .old は消す）。失敗しても何もしない。</summary>
    public static void Rotate(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= MaxBytes) return;
            File.Move(path, path + ".old", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : message + " | " + ex);

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            if (_path is null) return;
            try
            {
                string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
                // 1 件を 1 行に保つ（例外のスタックトレースなどの改行は詰める）
                string line = message.Replace("\r\n", " / ").Replace('\n', '/').Replace('\r', '/');
                File.AppendAllText(_path, $"{time} {level} {line}{Environment.NewLine}", new UTF8Encoding(false));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
