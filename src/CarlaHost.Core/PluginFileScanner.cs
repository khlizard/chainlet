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
        foreach (var root in folders)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            Walk(root, root, 0, result, seen, ct);
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private static void Walk(string root, string dir, int depth, List<PluginFile> result, HashSet<string> seen, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string[] entries;
        try { entries = Directory.GetFileSystemEntries(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

        foreach (var entry in entries)
        {
            bool isDir = Directory.Exists(entry);
            string ext = System.IO.Path.GetExtension(entry).ToLowerInvariant();
            string? type = ext switch { ".vst3" => "VST3", ".clap" => "CLAP", ".dll" when !isDir => "VST2", _ => null };
            if (type is not null)
            {
                if (seen.Add(entry))
                    result.Add(new PluginFile(entry, System.IO.Path.GetFileNameWithoutExtension(entry), type, root));
                continue; // バンドルディレクトリの中には入らない
            }
            if (isDir && depth < MaxDepth) Walk(root, entry, depth + 1, result, seen, ct);
        }
    }
}
