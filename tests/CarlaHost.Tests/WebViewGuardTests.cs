using System.Text.RegularExpressions;

namespace CarlaHost.Tests;

/// <summary>
/// WebView2 の守りの設定（ブラウザの動作を止める、CSP）が消えていないかを、ソースを読んで確かめる。
/// 消えても画面の見た目は変わらないので、テストで固定する。
/// </summary>
public class WebViewGuardTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "CarlaHost.slnx"))) return dir.FullName;
        throw new InvalidOperationException("リポジトリのルート（CarlaHost.slnx）が見つからない");
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root, .. parts]));

    // ---- MainWindow.xaml.cs ----------------------------------------------------------

    private static readonly string[] RequiredHostSettings =
    [
        "AreBrowserAcceleratorKeysEnabled = false",
        "AreDevToolsEnabled = false",
        "IsZoomControlEnabled = false",
        "IsPinchZoomEnabled = false",
        "IsStatusBarEnabled = false",
        "DownloadStarting +=",
        "NewWindowRequested +=",
        "NavigationStarting +=",
        "ContextMenuRequested +=",
    ];

    /// <summary>source に無い設定の一覧。コメント行は数えない。</summary>
    internal static List<string> MissingHostSettings(string source)
    {
        var code = string.Join('\n', source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return RequiredHostSettings.Where(s => !code.Contains(s, StringComparison.Ordinal)).ToList();
    }

    [Fact]
    public void MainWindow_KeepsBrowserBehaviorDisabled() =>
        Assert.Empty(MissingHostSettings(Read("src", "CarlaHost.App", "MainWindow.xaml.cs")));

    [Fact]
    public void MissingHostSettings_DetectsRemovedOrCommentedOut()
    {
        string ok = string.Join('\n', RequiredHostSettings);
        Assert.Empty(MissingHostSettings(ok));
        string commented = ok.Replace("IsZoomControlEnabled = false", "// IsZoomControlEnabled = false");
        Assert.Equal(["IsZoomControlEnabled = false"], MissingHostSettings(commented));
    }

    // ---- index.html ------------------------------------------------------------------

    /// <summary>index.html の CSP とインラインのコードの違反の一覧。</summary>
    internal static List<string> HtmlViolations(string html)
    {
        var v = new List<string>();
        var csp = Regex.Match(html, "<meta\\s+http-equiv=\"Content-Security-Policy\"\\s+content=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        if (!csp.Success)
        {
            v.Add("CSP の meta が無い");
        }
        else
        {
            string policy = csp.Groups[1].Value;
            if (!Regex.IsMatch(policy, @"(^|;)\s*script-src\s")) v.Add("script-src が無い");
            if (policy.Contains("unsafe-inline", StringComparison.OrdinalIgnoreCase)) v.Add("unsafe-inline がある");
            if (policy.Contains("unsafe-eval", StringComparison.OrdinalIgnoreCase)) v.Add("unsafe-eval がある");
        }
        if (Regex.IsMatch(html, @"<script(?![^>]*\ssrc=)[^>]*>", RegexOptions.IgnoreCase)) v.Add("インラインの script がある");
        if (Regex.IsMatch(html, @"<style[\s>]", RegexOptions.IgnoreCase)) v.Add("style 要素がある");
        if (Regex.IsMatch(html, @"\son[a-z]+\s*=", RegexOptions.IgnoreCase)) v.Add("on… 属性のイベントハンドラーがある");
        if (Regex.IsMatch(html, @"\sstyle\s*=", RegexOptions.IgnoreCase)) v.Add("style 属性がある");
        return v;
    }

    [Fact]
    public void IndexHtml_HasStrictCspAndNoInlineCode() =>
        Assert.Empty(HtmlViolations(Read("src", "CarlaHost.App", "wwwroot", "index.html")));

    [Theory]
    [InlineData("<head><script type=\"module\" src=\"js/app.js\"></script></head>", "CSP の meta が無い")]
    [InlineData(Csp + "<script>alert(1)</script>", "インラインの script がある")]
    [InlineData(Csp + "<style>a{}</style>", "style 要素がある")]
    [InlineData(Csp + "<button onclick=\"x()\">", "on… 属性のイベントハンドラーがある")]
    [InlineData(Csp + "<p style=\"color:red\">", "style 属性がある")]
    [InlineData("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self' 'unsafe-inline'\">", "unsafe-inline がある")]
    [InlineData("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'\">", "script-src が無い")]
    public void HtmlViolations_DetectsEachProblem(string html, string expected) =>
        Assert.Contains(expected, HtmlViolations(html));

    [Fact]
    public void HtmlViolations_AcceptsCleanPage() =>
        Assert.Empty(HtmlViolations(Csp + "<script type=\"module\" src=\"js/app.js\"></script><p class=\"x\">ok</p>"));

    private const string Csp = "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'self'; script-src 'self'\">";
}
