using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CarlaHost.Core;

/// <summary>
/// 画面とダイアログの文言。言語ごとの JSON（wwwroot/i18n/&lt;言語&gt;.json、画面の JS と同じファイル）から読む。
/// <list type="bullet">
/// <item>キーは場所ごとの点区切り（例：error.args.integer）。差し込みは名前つきの {name}</item>
/// <item>数で語形が変わる文は key_one（1 のとき）と key_other を置き、<see cref="N"/> で選ぶ（日本語は _other だけ）</item>
/// <item>今の言語に無いキーは英語、それも無ければキーそのものを返す</item>
/// </list>
/// 別スレッド（LoadGuard のダイアログなど）からも読むので、中身は差し替えるだけで書き換えない。
/// </summary>
public static partial class Strings
{
    /// <summary>対応している言語。auto で決まらないときと、文言が欠けているときは <see cref="Fallback"/> を使う。</summary>
    public static readonly IReadOnlyList<string> Languages = ["ja", "en"];

    public const string Fallback = "en";

    private sealed record Catalog(string Language, IReadOnlyDictionary<string, string> Texts, IReadOnlyDictionary<string, string> Fallback);

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _all =
        new Dictionary<string, IReadOnlyDictionary<string, string>>();

    private static volatile Catalog _current = new(Fallback, new Dictionary<string, string>(), new Dictionary<string, string>());

    /// <summary>今の言語（"ja" / "en"）。</summary>
    public static string Language => _current.Language;

    /// <summary>folder の &lt;言語&gt;.json をすべて読む。読めなかった言語は空のまま（キーがそのまま出る）。</summary>
    public static void Load(string folder)
    {
        var all = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (string lang in Languages)
        {
            all[lang] = ReadCatalog(Path.Combine(folder, lang + ".json"));
        }
        _all = all;
        Use(_current.Language);
    }

    /// <summary>1 つの言語の文言。無い・壊れているときは空。</summary>
    public static IReadOnlyDictionary<string, string> ReadCatalog(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new Dictionary<string, string>();
        }
    }

    /// <summary>使う言語を切り替える（"ja" / "en"。それ以外は <see cref="Fallback"/>）。</summary>
    public static void Use(string language)
    {
        string lang = Languages.Contains(language) ? language : Fallback;
        var empty = new Dictionary<string, string>();
        _current = new Catalog(lang, _all.GetValueOrDefault(lang) ?? empty, _all.GetValueOrDefault(Fallback) ?? empty);
    }

    /// <summary>設定の値（"auto" / "ja" / "en"）から使う言語を決める。auto は Windows の表示言語（ui）が日本語なら ja、それ以外は en。</summary>
    public static string Resolve(string? setting, CultureInfo? ui = null)
    {
        if (setting is not null && Languages.Contains(setting)) return setting;
        string name = (ui ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName;
        return Languages.Contains(name) ? name : Fallback;
    }

    /// <summary>key の文言に args を差し込む。</summary>
    public static string T(string key, params (string Name, object? Value)[] args)
    {
        var c = _current;
        string text = c.Texts.GetValueOrDefault(key) ?? c.Fallback.GetValueOrDefault(key) ?? key;
        return args.Length == 0 ? text : Fill(text, args);
    }

    /// <summary>数 n で語形を選ぶ（n が 1 で key_one があればそれ、ほかは key_other）。n は {n} に入る。</summary>
    public static string N(string key, long n, params (string Name, object? Value)[] args)
    {
        var c = _current;
        string one = key + "_one";
        string pick = n == 1 && (c.Texts.ContainsKey(one) || (!c.Texts.ContainsKey(key + "_other") && c.Fallback.ContainsKey(one)))
            ? one : key + "_other";
        return T(pick, [("n", n), .. args]);
    }

    private static string Fill(string text, (string Name, object? Value)[] args) =>
        Placeholder().Replace(text, m =>
        {
            foreach (var (name, value) in args)
            {
                if (name == m.Groups[1].Value) return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            }
            return m.Value;
        });

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
