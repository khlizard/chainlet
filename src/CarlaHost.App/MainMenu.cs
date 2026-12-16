using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CarlaHost.Core;

namespace CarlaHost.App;

/// <summary>画面（presenter.js）が決めるメニューの状態。BRIDGE.md の setMenu。</summary>
/// <param name="CanOperate">ファイル操作とオーディオ設定を選べるか。</param>
/// <param name="CanAbout">「このアプリについて」を選べるか。</param>
public sealed record MenuState(bool CanOperate, bool CanAbout, string Theme, string Language);

/// <summary>
/// ウィンドウ上部のメインメニュー。選んだ項目は <see cref="Invoked"/> で画面に渡し、実行するかは画面が決める。
/// 画面から最初の <see cref="Update"/> が来るまで（画面を出せなかったときも）、選べるのは「終了」だけ。
/// Ctrl+N などのキーは画面の js/shortcuts.js が受ける。ここでは表示するだけ（両方で受けると 2 回動く）。
/// </summary>
internal sealed class MainMenu : Menu
{
    private readonly List<(MenuItem Item, Func<string> Text)> _texts = [];
    private readonly List<MenuItem> _operations = [];
    private readonly List<(MenuItem Item, string Value)> _themes = [];
    private readonly List<(MenuItem Item, string Value)> _languages = [];
    private readonly MenuItem _about, _theme, _language;
    private MenuState? _state;
    private bool _updating; // Update が印を付け外ししている間

    /// <summary>項目が選ばれた。command は BRIDGE.md の menu イベントの値、value はテーマか言語。</summary>
    public event Action<string, string?>? Invoked;

    public event Action? ExitRequested;

    public MainMenu()
    {
        var file = Add(this, () => Strings.T("menu.file"));
        Operation(file, () => Strings.T("menu.new"), "new", "Ctrl+N");
        Operation(file, () => Strings.T("menu.open"), "open", "Ctrl+O");
        Operation(file, () => Strings.T("menu.save"), "save", "Ctrl+S");
        Operation(file, () => Strings.T("menu.saveAs"), "saveAs", "Ctrl+Shift+S");
        file.Items.Add(new Separator());
        Add(file, () => Strings.T("menu.exit")).Click += (_, _) => ExitRequested?.Invoke();

        var settings = Add(this, () => Strings.T("menu.settings"));
        Operation(settings, () => Strings.T("menu.audio"), "audio");
        settings.Items.Add(new Separator());
        _theme = Add(settings, () => Strings.T("menu.theme"));
        Choice(_theme, _themes, () => Strings.T("menu.themeAuto"), "theme", "auto");
        Choice(_theme, _themes, () => Strings.T("menu.themeLight"), "theme", "light");
        Choice(_theme, _themes, () => Strings.T("menu.themeDark"), "theme", "dark");
        _language = Add(settings, () => Strings.T("menu.language"));
        Choice(_language, _languages, () => Strings.T("menu.languageAuto"), "language", "auto");
        // 言語の名前は、どの言語の画面でもその言語で書く（読めない言語の画面からでも戻れるように）
        Choice(_language, _languages, () => "日本語", "language", "ja");
        Choice(_language, _languages, () => "English", "language", "en");

        var help = Add(this, () => Strings.T("menu.help"));
        _about = Add(help, () => Strings.T("menu.about"));
        _about.Click += (_, _) => Invoked?.Invoke("about", null);

        // Fluent の見出しは上下に 4px の余白を持ち、バーが 46px になる。詰めて 40px にする
        foreach (var top in Items.OfType<MenuItem>()) top.Margin = new Thickness(0, -3, 0, -3);
        Update(null);
    }

    /// <summary>選べるか・選択中の印・文言（言語を切り替えたあとのため）を合わせる。state が null なら「終了」以外を選べなくする。</summary>
    public void Update(MenuState? state)
    {
        _state = state;
        foreach (var (item, text) in _texts) item.Header = text();
        foreach (var item in _operations) item.IsEnabled = state is { CanOperate: true };
        _about.IsEnabled = state is { CanAbout: true };
        _theme.IsEnabled = _language.IsEnabled = state is not null;
        _updating = true;
        foreach (var (item, value) in _themes) item.IsChecked = value == state?.Theme;
        foreach (var (item, value) in _languages) item.IsChecked = value == state?.Language;
        _updating = false;
    }

    private string? _themeName; // 今の見た目（"Light" / "Dark"）。null は WPF の既定

    /// <summary>見た目を Windows 11 の標準（WPF の Fluent）のライト・ダークにする。ハイコントラストでは WPF の既定のまま（Windows の配色に従う）。</summary>
    public void ApplyTheme(bool dark)
    {
        string? name = SystemParameters.HighContrast ? null : dark ? "Dark" : "Light";
        if (name == _themeName) return;
        _themeName = name;
        Resources.MergedDictionaries.Clear();
        if (name is null)
        {
            ClearValue(BackgroundProperty);
            ClearValue(ForegroundProperty);
            return;
        }
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.{name}.xaml"),
        });
        // 辞書をメニューにだけ足すと、バーの背景と文字の色は付かない。背景はウィンドウの色（tokens.css の --bg）を透かす
        Background = Brushes.Transparent;
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
    }

    /// <summary>開いているメニューを閉じる。</summary>
    public void CloseAll()
    {
        foreach (var top in Items.OfType<MenuItem>()) top.IsSubmenuOpen = false;
    }

    private bool _altAlone; // Alt を押してから、ほかのキーを押していない

    /// <summary>
    /// view（WebView2）にフォーカスがあるときも、Alt・F10 でメニューに移り、Alt+F などで開けるようにする。
    /// WebView2 はキーを KeyDown / KeyUp として知らせるだけで、WPF のメニューのキー処理には届かない。
    /// </summary>
    public void AttachKeys(UIElement view)
    {
        view.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is Key.LeftAlt or Key.RightAlt)
            {
                if (!e.IsRepeat) _altAlone = Keyboard.Modifiers is ModifierKeys.Alt or ModifierKeys.None;
                return;
            }
            _altAlone = false;
            if (Keyboard.Modifiers == ModifierKeys.Alt && FindByAccessKey(key) is { } item)
            {
                e.Handled = true;
                item.Focus();
                item.IsSubmenuOpen = true;
            }
            else if (key == Key.F10 && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                FocusFirst();
            }
        };
        view.PreviewKeyUp += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is not (Key.LeftAlt or Key.RightAlt) || !_altAlone) return;
            _altAlone = false;
            e.Handled = true;
            FocusFirst();
        };
        view.LostKeyboardFocus += (_, _) => _altAlone = false; // Alt+Tab でほかのウィンドウへ移った
    }

    private void FocusFirst() => Items.OfType<MenuItem>().First().Focus();

    // 見出しの「_F」などの文字が key と同じ、一番上の項目
    private MenuItem? FindByAccessKey(Key key)
    {
        if (key is < Key.A or > Key.Z) return null;
        string mark = "_" + (char)('A' + (key - Key.A));
        return Items.OfType<MenuItem>().FirstOrDefault(i => i.Header is string h && h.Contains(mark, StringComparison.OrdinalIgnoreCase));
    }

    private MenuItem Add(ItemsControl parent, Func<string> text)
    {
        var item = new MenuItem();
        _texts.Add((item, text));
        parent.Items.Add(item);
        return item;
    }

    private void Operation(MenuItem parent, Func<string> text, string command, string gesture = "")
    {
        var item = Add(parent, text);
        item.InputGestureText = gesture;
        item.Click += (_, _) => Invoked?.Invoke(command, null);
        _operations.Add(item);
    }

    // 選択中の印は、画面が設定を変えたあとの Update で付く。IsCheckable は印を出すのに要るが、押すと勝手に切り替わるので戻す
    private void Choice(MenuItem parent, List<(MenuItem, string)> group, Func<string> text, string command, string value)
    {
        var item = Add(parent, text);
        item.IsCheckable = true;
        // Click でなく印の変化で受ける（読み上げソフトなどの「切り替え」は Click を起こさない）
        RoutedEventHandler toggled = (_, _) =>
        {
            if (_updating) return;
            Update(_state);
            Invoked?.Invoke(command, value);
        };
        item.Checked += toggled;
        item.Unchecked += toggled;
        group.Add((item, value));
    }
}
