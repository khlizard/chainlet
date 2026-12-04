using System.Text;

namespace CarlaHost.Core;

/// <summary>
/// ファイルを、同じフォルダの一時ファイルに書いてから置き換える。
/// 書いている途中でプロセスが落ちても（プラグインが落とすことがある）、元のファイルは壊れない。
/// </summary>
public static class AtomicFile
{
    // Dropbox・ウイルス対策・索引付けが、書いたばかりのファイルを一瞬つかむ。この間隔で置き換えを試し直す
    private static readonly int[] RetryDelaysMs = [20, 50, 100, 200, 400];

    /// <summary>text を UTF-8（BOM なし）で path に書く。フォルダが無ければ作る。</summary>
    public static void WriteAllText(string path, string text)
    {
        string full = Path.GetFullPath(path);
        string dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        // 置き換えられない相手（フォルダ・読み取り専用）は、待たずにすぐ分かる形で失敗させる
        FileAttributes? existing = File.Exists(full) ? File.GetAttributes(full) : null;
        if (Directory.Exists(full)) throw new IOException(Strings.T("file.folderExists", ("path", full)));
        if (existing is { } a && a.HasFlag(FileAttributes.ReadOnly)) throw new UnauthorizedAccessException(Strings.T("file.readOnly", ("path", full)));
        string tmp = Path.Combine(dir, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
        var encoding = new UTF8Encoding(false);
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = encoding.GetBytes(text);
                fs.Write(bytes);
                fs.Flush(flushToDisk: true); // 停電で空のファイルが残らないように
            }
            // 置き換えると元の属性（隠しファイルなど）が消えるので、一時ファイルに写しておく
            if (existing is { } attrs && (attrs & ~FileAttributes.Normal) != 0) File.SetAttributes(tmp, attrs);
            if (TryReplace(tmp, full)) return;
        }
        finally
        {
            TryDelete(tmp);
        }
        // 置き換えられなかった（ずっとつかまれている）ときは、直接書く。これも失敗したら例外のまま返す
        File.WriteAllText(full, text, encoding);
    }

    private static bool TryReplace(string tmp, string path)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                File.Move(tmp, path, overwrite: true);
                return true;
            }
            catch (Exception ex) when (IsTransient(ex) && i < RetryDelaysMs.Length)
            {
                Thread.Sleep(RetryDelaysMs[i]);
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                return false;
            }
        }
    }

    // 5 = アクセス拒否（削除待ちなど）、32 = 共有違反、33 = ロック違反
    private static bool IsTransient(Exception ex) =>
        ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
