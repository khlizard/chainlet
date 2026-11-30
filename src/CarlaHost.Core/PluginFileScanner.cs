namespace CarlaHost.Core;

public sealed record PluginFile(string Path, string Name, string Type, string Folder, string? Label = null, string? Vendor = null);

/// <summary>プラグインフォルダを再帰走査する（ファイル名だけを見る。DLL は読み込まない）。</summary>
public static class PluginFileScanner
{
    public const int MaxDepth = 6;

    public static List<PluginFile> Scan(IEnumerable<string> folders, CancellationToken ct = default)
    {
        var result = new List<PluginFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in folders)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string root;
            try { root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!Directory.Exists(root)) continue;
            Walk(root, root, 0, result, seen, visited, ct);
        }
        return result;
    }

    private static void Walk(string root, string dir, int depth, List<PluginFile> result, HashSet<string> seen, HashSet<string> visited, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // 同じフォルダを二度たどらない（ジャンクション・シンボリックリンクの輪、重なった検索先）。
        // 別ドライブへのリンクで置いたプラグインフォルダもあるので、リンク自体は飛ばさずにたどる
        if (!visited.Add(RealPath(dir))) return;
        string[] entries;
        try { entries = Directory.GetFileSystemEntries(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

        foreach (var entry in entries)
        {
            bool isDir = Directory.Exists(entry);
            string ext = Path.GetExtension(entry).ToLowerInvariant();
            string? type = ext switch { ".vst3" => "VST3", ".clap" => "CLAP", ".dll" when !isDir => "VST2", _ => null };
            if (type is not null)
            {
                if (seen.Add(entry))
                    result.Add(new PluginFile(entry, Path.GetFileNameWithoutExtension(entry), type, root));
                continue; // バンドルディレクトリの中には入らない
            }
            if (isDir && depth < MaxDepth) Walk(root, entry, depth + 1, result, seen, visited, ct);
        }
    }

    /// <summary>リンクをたどった先のフォルダ（リンクでなければそのまま）。</summary>
    internal static string RealPath(string dir)
    {
        try
        {
            if (new DirectoryInfo(dir).ResolveLinkTarget(returnFinalTarget: true) is { } target)
                return Path.TrimEndingDirectorySeparator(target.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return dir;
    }
}
