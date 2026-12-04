using System.Globalization;
using System.Text.RegularExpressions;
using CarlaHost.Core;

namespace CarlaHost.Tests;

/// <summary>
/// 文言ファイル（wwwroot/i18n/&lt;言語&gt;.json）と、それを使うコードがそろっているかを確かめる。
/// 片方の言語だけ直した、キーを打ち間違えた、画面に日本語を直書きした、を見つける。
/// </summary>
public class I18nTests
{
    private static readonly string AppDir = Path.Combine(TestSetup.Root, "src", "CarlaHost.App");
    private static readonly string Wwwroot = Path.Combine(AppDir, "wwwroot");

    private static IReadOnlyDictionary<string, string> Catalog(string lang) =>
        Strings.ReadCatalog(Path.Combine(TestSetup.I18nFolder, lang + ".json"));

    // 数で語形が変わる文の _one / _other を外したキー
    private static string BaseKey(string key) => Regex.Replace(key, "_(one|other)$", "");

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{(\w+)\}").Select(m => m.Groups[1].Value).Order());

    public static TheoryData<string> Languages() => [.. Strings.Languages];

    [Theory]
    [MemberData(nameof(Languages))]
    public void Catalog_IsReadableAndHasNoEmptyText(string lang)
    {
        var c = Catalog(lang);
        Assert.NotEmpty(c);
        Assert.All(c, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void Catalog_HasSameKeysAndPlaceholdersAsEnglish(string lang)
    {
        var en = Catalog("en");
        var c = Catalog(lang);
        Assert.Equal(en.Keys.Select(BaseKey).ToHashSet().Order(), c.Keys.Select(BaseKey).ToHashSet().Order());
        foreach (var (key, text) in c)
        {
            // 数で語形が変わる文は、どの言語にも _other がある
            if (key.EndsWith("_one", StringComparison.Ordinal)) Assert.True(c.ContainsKey(BaseKey(key) + "_other"), key);
            string other = en.GetValueOrDefault(key) ?? en[BaseKey(key) + "_other"];
            Assert.True(Placeholders(text) == Placeholders(other), $"{lang} {key}: {{{Placeholders(text)}}} / en {{{Placeholders(other)}}}");
        }
    }

    // ---- コードで使っているキー --------------------------------------------------------

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(Path.Combine(TestSetup.Root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal) || f.EndsWith(".html", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    // t("key") / tn("key") / tParts("key")（JS）、Strings.T("key") / Strings.N("key")（C#）、data-i18n*="key"（HTML）
    private static readonly Regex KeyUse = new(
        @"(?:(?<![\w$])(?:t|tn|tParts)|Strings\.(?:T|N))\(""(?<key>[A-Za-z0-9_.]+)""|data-i18n(?:-aria|-title)?=""(?<key>[^""]+)""");

    private static HashSet<string> UsedKeys() =>
        SourceFiles().SelectMany(f => KeyUse.Matches(File.ReadAllText(f)).Select(m => m.Groups["key"].Value)).ToHashSet();

    [Fact]
    public void Keys_UsedInCode_AreInCatalog()
    {
        var known = Catalog("en").Keys.Select(BaseKey).ToHashSet();
        var used = UsedKeys();
        Assert.NotEmpty(used);
        Assert.Empty(used.Where(k => !known.Contains(k)).Order());
    }

    [Fact]
    public void Keys_InCatalog_AreUsed()
    {
        var used = UsedKeys();
        Assert.Empty(Catalog("en").Keys.Select(BaseKey).Distinct().Where(k => !used.Contains(k)).Order());
    }

    // ---- 画面に日本語を直書きしていない ------------------------------------------------

    private static readonly Regex Japanese = new(@"[぀-ヿ一-鿿！-～、。「」〜]");

    /// <summary>コメントを除いた行のうち、日本語を含むもの。// i18n-ok を付けた行（言語の名前など）は除く。</summary>
    private static IEnumerable<string> JapaneseLines(string file)
    {
        string text = File.ReadAllText(file);
        text = Regex.Replace(text, @"/\*.*?\*/|<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Contains("// i18n-ok", StringComparison.Ordinal)) continue;
            string code = Regex.Replace(line, @"(^|\s)//.*$", "");
            if (Japanese.IsMatch(code)) yield return $"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}";
        }
    }

    [Fact]
    public void Screen_HasNoHardCodedJapanese()
    {
        var files = Directory.EnumerateFiles(Path.Combine(Wwwroot, "js"), "*.js")
            .Where(f => Path.GetFileName(f) != "mock.js") // ブラウザだけで試すときの仮のホスト（日本語のデバイス名を真似ている）
            .Append(Path.Combine(Wwwroot, "index.html"))
            .Concat(Directory.EnumerateFiles(Path.Combine(Wwwroot, "css"), "*.css"));
        Assert.Empty(files.SelectMany(JapaneseLines));
    }

    // ---- Strings ----------------------------------------------------------------------

    [Theory]
    [InlineData("ja", "en-US", "ja")]
    [InlineData("en", "ja-JP", "en")]
    [InlineData("auto", "ja-JP", "ja")]
    [InlineData("auto", "en-GB", "en")]
    [InlineData("auto", "de-DE", "en")]
    [InlineData(null, "ja-JP", "ja")]
    [InlineData("fr", "fr-FR", "en")]
    public void Resolve_UsesWindowsLanguageForAuto(string? setting, string ui, string expected) =>
        Assert.Equal(expected, Strings.Resolve(setting, CultureInfo.GetCultureInfo(ui)));

    [Theory]
    [InlineData(null, "auto")]
    [InlineData("auto", "auto")]
    [InlineData("ja", "ja")]
    [InlineData("en", "en")]
    [InlineData("EN", "auto")]
    [InlineData("fr", "auto")]
    public void NormalizeLanguage_KeepsKnownValuesOnly(string? value, string expected) =>
        Assert.Equal(expected, AppSettings.NormalizeLanguage(value));

    [Fact]
    public void T_FillsPlaceholdersAndFallsBack()
    {
        try
        {
            Strings.Use("en");
            Assert.Equal("Missing argument: x", Strings.T("args.missing", ("name", "x")));
            Assert.Equal("Sample rate must be 1–10", Strings.T("args.range", ("label", Strings.T("audio.sampleRate")), ("min", 1), ("max", 10)));
            Assert.Equal("no.such.key", Strings.T("no.such.key"));
            Strings.Use("xx"); // 対応していない言語は英語
            Assert.Equal("en", Strings.Language);
        }
        finally
        {
            Strings.Use("ja");
        }
        Assert.Equal("引数がありません: x", Strings.T("args.missing", ("name", "x")));
    }

    [Fact]
    public void N_PicksSingularOnlyWhereTheLanguageHasOne()
    {
        try
        {
            Strings.Use("en");
            Assert.Equal("1 dropout", Strings.N("topbar.xruns", 1));
            Assert.Equal("2 dropouts", Strings.N("topbar.xruns", 2));
            Assert.Equal("0 dropouts", Strings.N("topbar.xruns", 0));
        }
        finally
        {
            Strings.Use("ja");
        }
        Assert.Equal("音切れ 1 回", Strings.N("topbar.xruns", 1));
    }

    [Fact]
    public void ErrorMessages_FollowTheCurrentLanguage()
    {
        try
        {
            Strings.Use("en");
            var e = Assert.Throws<ArgumentException>(() => BridgeArgs.Int(System.Text.Json.JsonDocument.Parse("{\"x\":\"1\"}").RootElement, "x"));
            Assert.Equal("Must be an integer: x", e.Message);
        }
        finally
        {
            Strings.Use("ja");
        }
    }

    [Fact]
    public void Settings_Language_RoundTripsAndIsNotInProject()
    {
        string dir = Path.Combine(Path.GetTempPath(), "chainlet-i18n-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            SettingsStore.Save(path, new AppSettings { Language = "en" });
            Assert.Equal("en", SettingsStore.Load(path).Language);
            File.WriteAllText(path, "{ \"language\": \"klingon\" }");
            Assert.Equal("auto", SettingsStore.Load(path).Language);

            var s = new AppSettings { Language = "ja" };
            new ProjectSettings { Driver = "ASIO" }.ApplyTo(s);
            Assert.Equal("ja", s.Language);
            Assert.DoesNotContain("language", System.Text.Json.JsonSerializer.Serialize(ProjectSettings.From(s), SettingsStore.Json));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
