using System.Text.Json;

namespace CarlaHost.Core;

public sealed record Vst3ClassEntry(string Name, string ClassId, string Vendor);

public sealed record Vst3ScanResult(bool Ok, List<Vst3ClassEntry> Classes, string? Error);

/// <summary>VST3 ファイルごとのクラス一覧キャッシュ。ファイルの更新時刻とサイズが変わるまで再スキャンしない。</summary>
public sealed class Vst3ClassCache
{
    public sealed class Item
    {
        public long Ticks { get; set; }
        public long Length { get; set; }
        public bool Ok { get; set; }
        public List<Vst3ClassEntry> Classes { get; set; } = new();
        public string? Error { get; set; }
    }

    private sealed class FileModel
    {
        public Dictionary<string, Item> Entries { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly object _lock = new();
    private Dictionary<string, Item> _entries = new(StringComparer.OrdinalIgnoreCase);

    public string FilePath { get; }

    public Vst3ClassCache(string filePath) => FilePath = filePath;

    /// <summary>読み込む。無い・壊れている場合は空。</summary>
    public static Vst3ClassCache Load(string cacheFilePath)
    {
        var cache = new Vst3ClassCache(cacheFilePath);
        try
        {
            if (!File.Exists(cacheFilePath)) return cache;
            var m = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(cacheFilePath), Json);
            if (m?.Entries is null) return cache;
            foreach (var (k, v) in m.Entries)
            {
                if (string.IsNullOrEmpty(k) || v is null) continue;
                // 手で書き換えた・古い形式のファイルの壊れた項目で、一覧全体が例外にならないように捨てる
                v.Classes = (v.Classes ?? new()).Where(c => c is { Name: not null, ClassId: not null })
                    .Select(c => c with { Vendor = c.Vendor ?? "" }).ToList();
                cache._entries[k] = v;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            cache._entries.Clear();
        }
        return cache;
    }

    public void Save()
    {
        FileModel m;
        lock (_lock) m = new FileModel { Entries = new Dictionary<string, Item>(_entries, StringComparer.OrdinalIgnoreCase) };
        AtomicFile.WriteAllText(FilePath, JsonSerializer.Serialize(m, Json));
    }

    /// <summary>キャッシュがありスタンプが一致すれば結果を返す。</summary>
    public Vst3ScanResult? TryGet(string pluginPath)
    {
        var (ticks, length) = Stamp(pluginPath);
        lock (_lock)
        {
            if (_entries.TryGetValue(pluginPath, out var it) && it.Ticks == ticks && it.Length == length)
                return new Vst3ScanResult(it.Ok, [.. it.Classes], it.Error);
        }
        return null;
    }

    public void Set(string pluginPath, Vst3ScanResult result, (long Ticks, long Length)? stamp = null)
    {
        var (ticks, length) = stamp ?? Stamp(pluginPath);
        lock (_lock)
            _entries[pluginPath] = new Item { Ticks = ticks, Length = length, Ok = result.Ok, Classes = [.. result.Classes], Error = result.Error };
    }

    /// <summary>LastWriteTimeUtc.Ticks と長さ。バンドルは中の x86_64-win バイナリ、無ければディレクトリ自身（長さ 0）。</summary>
    public static (long Ticks, long Length) Stamp(string pluginPath)
    {
        try
        {
            if (Directory.Exists(pluginPath))
            {
                string bin = Path.Combine(pluginPath, "Contents", "x86_64-win", Path.GetFileNameWithoutExtension(pluginPath) + ".vst3");
                if (File.Exists(bin))
                {
                    var bi = new FileInfo(bin);
                    return (bi.LastWriteTimeUtc.Ticks, bi.Length);
                }
                return (Directory.GetLastWriteTimeUtc(pluginPath).Ticks, 0);
            }
            var fi = new FileInfo(pluginPath);
            return fi.Exists ? (fi.LastWriteTimeUtc.Ticks, fi.Length) : (0, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, 0);
        }
    }
}

/// <summary>プラグインファイル一覧のうち VST3 を、中のクラス（プラグイン）ごとの項目へ展開する。</summary>
public static class PluginCatalog
{
    public static async Task<List<PluginFile>> ExpandAsync(
        IReadOnlyList<PluginFile> files, Vst3ClassCache cache,
        Func<string, CancellationToken, Task<Vst3ScanResult>> scan, int maxParallel = 4, CancellationToken ct = default)
    {
        var results = new Dictionary<string, Vst3ScanResult>(StringComparer.OrdinalIgnoreCase);
        var todo = new List<string>();
        foreach (var f in files)
        {
            if (f.Type != "VST3" || results.ContainsKey(f.Path) || todo.Contains(f.Path, StringComparer.OrdinalIgnoreCase)) continue;
            var hit = cache.TryGet(f.Path);
            if (hit is not null) results[f.Path] = hit;
            else todo.Add(f.Path);
        }

        if (todo.Count > 0)
        {
            using var gate = new SemaphoreSlim(Math.Max(1, maxParallel));
            var scanned = await Task.WhenAll(todo.Select(async path =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var stamp = Vst3ClassCache.Stamp(path); // スキャン前のスタンプ（途中で変わったら次回再スキャン）
                    Vst3ScanResult r;
                    try { r = await scan(path, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { r = new Vst3ScanResult(false, new(), ex.Message); }
                    return (path, r, stamp);
                }
                finally { gate.Release(); }
            }));
            foreach (var (path, r, stamp) in scanned)
            {
                cache.Set(path, r, stamp);
                results[path] = r;
            }
            try { cache.Save(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        var list = new List<PluginFile>();
        var vst3Keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            if (f.Type == "VST3" && results.TryGetValue(f.Path, out var r) && r.Ok && r.Classes.Count > 0)
            {
                foreach (var c in r.Classes)
                {
                    list.Add(new PluginFile(f.Path, c.Name, "VST3", f.Folder, c.ClassId, string.IsNullOrEmpty(c.Vendor) ? null : c.Vendor));
                    AddVst3Keys(vst3Keys, Path.GetFileNameWithoutExtension(f.Path), c.Vendor);
                    AddVst3Keys(vst3Keys, c.Name, c.Vendor);
                }
            }
            else list.Add(f);
        }
        // 同じプラグインの VST2 版は出さない（VST3 が読めたものだけが対象）
        list.RemoveAll(p => p.Type == "VST2" && Vst2Keys(p.Name).Any(vst3Keys.Contains));
        list.Sort((a, b) =>
        {
            int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
        });
        return list;
    }

    // 名前の照合用キー。英数字の語だけを小文字でつなぎ、ビット数や形式を表す語（x64, 64, vst, vst3 など）は除く。
    // 例："OTT_x64" → "ott"、"Little AlterBoy" → "littlealterboy"、"WaveShell1-VST3 14.12_x64" → "waveshell11412"
    private static readonly HashSet<string> IgnoredWords = new(StringComparer.Ordinal) { "x64", "x86", "64", "32", "vst", "vst2", "vst3" };

    private static string NameKey(string name)
    {
        var words = System.Text.RegularExpressions.Regex.Split(name.ToLowerInvariant(), "[^a-z0-9]+")
            .Where(w => w.Length > 0 && !IgnoredWords.Contains(w));
        return string.Concat(words);
    }

    private static void AddVst3Keys(HashSet<string> keys, string name, string? vendor)
    {
        string k = NameKey(name);
        if (k.Length == 0) return;
        keys.Add(k);
        // "iZotope Iris 2" のようにメーカー名で始まるものは、メーカー名を除いた形でも照合する
        if (string.IsNullOrEmpty(vendor)) return;
        string full = NameKey(vendor);
        string first = NameKey(vendor.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");
        foreach (var v in new[] { full, first })
            if (v.Length > 0 && k.Length > v.Length && k.StartsWith(v, StringComparison.Ordinal)) keys.Add(k[v.Length..]);
    }

    private static IEnumerable<string> Vst2Keys(string name)
    {
        string k = NameKey(name);
        if (k.Length == 0) yield break;
        yield return k;
        // iZotope の VST2 はファイル名が "iZIris2" のように "iZ" で始まる
        if (k.Length > 2 && k.StartsWith("iz", StringComparison.Ordinal)) yield return k[2..];
    }
}
