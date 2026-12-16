using System.Text.RegularExpressions;
using CarlaHost.Core;

namespace CarlaHost.Tests;

/// <summary>メインメニュー（MainMenu.cs）と、選ばれた項目を受ける画面（presenter.js）・文言がそろっているかを確かめる。</summary>
public class MainMenuTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([TestSetup.Root, "src", "CarlaHost.App", .. parts]));

    [Fact]
    public void Commands_AreAllHandledByPresenter()
    {
        string menu = Read("MainMenu.cs");
        var sent = Regex.Matches(menu, @"Operation\(\w+, .*?, ""(\w+)""|Choice\(.*?, ""(theme|language)"", |Invoke\(""(\w+)"", null\)")
            .Select(m => m.Groups.Values.Skip(1).First(g => g.Success).Value).ToHashSet();
        Assert.Equal(["about", "audio", "language", "new", "open", "save", "saveAs", "theme"], sent.Order(StringComparer.Ordinal));

        string onMenu = Regex.Match(Read("wwwroot", "js", "presenter.js"), @"function onMenu\(.*?\n\}", RegexOptions.Singleline).Value;
        var handled = Regex.Matches(onMenu, @"case ""(\w+)""").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Equal(sent.Order(StringComparer.Ordinal), handled.Order(StringComparer.Ordinal));
    }

    // 同じ階層で同じ文字を使うと、Alt+文字で選べない項目ができる
    [Theory]
    [InlineData("ja")]
    [InlineData("en")]
    public void AccessKeys_AreUniqueInEachMenu(string lang)
    {
        var texts = Strings.ReadCatalog(Path.Combine(TestSetup.I18nFolder, lang + ".json"));
        string[][] menus =
        [
            ["menu.file", "menu.settings", "menu.help"],
            ["menu.new", "menu.open", "menu.save", "menu.saveAs", "menu.exit"],
            ["menu.audio", "menu.theme", "menu.language"],
            ["menu.themeAuto", "menu.themeLight", "menu.themeDark"],
            ["menu.languageAuto"],
            ["menu.about"],
        ];
        Assert.Equal(texts.Keys.Where(k => k.StartsWith("menu.", StringComparison.Ordinal)).Order(), menus.SelectMany(m => m).Order());
        foreach (var menu in menus)
        {
            var keys = menu.Select(k => Assert.Single(Regex.Matches(texts[k], "_([A-Z])", RegexOptions.IgnoreCase)).Groups[1].Value.ToUpperInvariant()).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }
}
