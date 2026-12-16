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

    // ---- WebViewGuards.cs・MainWindow.xaml.cs ----------------------------------------

    private static readonly string[] RequiredHostSettings =
    [
        "AreBrowserAcceleratorKeysEnabled = false",
        "AreDevToolsEnabled = false",
        "IsZoomControlEnabled = false",
        "IsPinchZoomEnabled = false",
        "IsSwipeNavigationEnabled = false",
        "IsGeneralAutofillEnabled = false",
        "IsPasswordAutosaveEnabled = false",
        "AreHostObjectsAllowed = false",
        "IsStatusBarEnabled = false",
        "DownloadStarting +=",
        "NewWindowRequested +=",
        "NavigationStarting +=",
        "ContextMenuRequested +=",
        "CoreWebView2HostResourceAccessKind.DenyCors",
        "_guards.Apply(core)",
        "AllowExternalDrop = false",
    ];

    /// <summary>source に無い設定の一覧。コメント行は数えない。</summary>
    internal static List<string> MissingHostSettings(string source)
    {
        var code = string.Join('\n', source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return RequiredHostSettings.Where(s => !code.Contains(s, StringComparison.Ordinal)).ToList();
    }

    [Fact]
    public void Host_KeepsBrowserBehaviorDisabled() =>
        Assert.Empty(MissingHostSettings(Read("src", "CarlaHost.App", "WebViewGuards.cs") + "\n" + Read("src", "CarlaHost.App", "MainWindow.xaml.cs")));

    [Fact]
    public void MissingHostSettings_DetectsRemovedOrCommentedOut()
    {
        string ok = string.Join('\n', RequiredHostSettings);
        Assert.Empty(MissingHostSettings(ok));
        string commented = ok.Replace("IsZoomControlEnabled = false", "// IsZoomControlEnabled = false");
        Assert.Equal(["IsZoomControlEnabled = false"], MissingHostSettings(commented));
    }

    // ---- guards.js -------------------------------------------------------------------

    // ホストの設定では止められないマウスとドラッグの動作。capture 段で受けないと、
    // 途中の要素の stopPropagation で漏れる
    private static readonly string[] RequiredCaptureEvents = ["mousedown", "mouseup", "dragstart"];

    /// <summary>guards.js で capture 段に登録していないイベントの一覧。コメント行は数えない。</summary>
    internal static List<string> MissingCaptureListeners(string source)
    {
        var code = string.Join('\n', source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        return RequiredCaptureEvents
            .Where(ev => !Regex.IsMatch(code,
                // 次の addEventListener までに「, true)」で閉じているか（別の登録の true を拾わない）
                $@"window\.addEventListener\(\s*""{ev}""\s*,(?:(?!addEventListener)[\s\S])*?,\s*true\s*\)"))
            .ToList();
    }

    [Fact]
    public void GuardsJs_StopsMouseAndDragInCapturePhase() =>
        Assert.Empty(MissingCaptureListeners(Read("src", "CarlaHost.App", "wwwroot", "js", "guards.js")));

    [Fact]
    public void MissingCaptureListeners_DetectsRemovedOrBubblePhase()
    {
        const string ok = """
            window.addEventListener("mousedown", onMouse, true);
            window.addEventListener("mouseup", onMouse, true);
            window.addEventListener("dragstart", (e) => {
              e.preventDefault();
            }, true);
            """;
        Assert.Empty(MissingCaptureListeners(ok));
        Assert.Equal(["mouseup"], MissingCaptureListeners(ok.Replace("window.addEventListener(\"mouseup\", onMouse, true);", "")));
        Assert.Equal(["mousedown"], MissingCaptureListeners(ok.Replace("\"mousedown\", onMouse, true", "\"mousedown\", onMouse")));
    }

    // ---- app.css・csproj -------------------------------------------------------------

    // ボタンの中の文字を選べるようにすると、ドラッグして離したときにボタンが押される（パスを選ぶとプラグインが追加された）
    [Fact]
    public void AppCss_DoesNotAllowSelectionInsideAddButtons() =>
        Assert.DoesNotMatch(@"\.add-item[^{}]*\{[^}]*user-select:\s*(text|all)", Read("src", "CarlaHost.App", "wwwroot", "css", "app.css"));

    // dialog はブラウザの既定で user-select: text になり、body の指定が届かない
    [Fact]
    public void AppCss_StopsSelectionInDialogs() =>
        Assert.Matches(@"(?m)^dialog\s*\{[^}]*user-select:\s*none", Read("src", "CarlaHost.App", "wwwroot", "css", "app.css"));

    [Fact]
    public void AppProject_DoesNotShipMockHost() =>
        Assert.Contains("Exclude=\"wwwroot\\js\\mock.js\"", Read("src", "CarlaHost.App", "CarlaHost.App.csproj"));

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
