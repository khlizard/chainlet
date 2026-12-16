using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using CarlaHost.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace CarlaHost.App;

public partial class MainWindow : Window
{
    private EngineService? _service;
    private Bridge? _bridge;
    private string _theme;

    public MainWindow()
    {
        // 文言（画面の JS と同じファイル）。メニューを作る前に読む。エンジンや復帰のダイアログより先に言語を決める
        var settings = SettingsStore.Load(SettingsStore.DefaultPath);
        Strings.Load(Path.Combine(AppContext.BaseDirectory, "wwwroot", "i18n"));
        Strings.Use(Strings.Resolve(settings.Language));
        InitializeComponent();
        FitToWorkArea();
        // 画面が出るまでの背景を、ページの背景色（tokens.css の --bg）に合わせてちらつきを抑える
        _theme = settings.Theme;
        ApplyTheme();
        SourceInitialized += (_, _) => ApplyTheme(); // タイトルバーはウィンドウハンドルができてから
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        MainMenu.ExitRequested += Close;
        MainMenu.AttachKeys(WebView);
        WebView.GotFocus += (_, _) => MainMenu.CloseAll(); // 画面（別プロセスの窓）を押してもメニューは自分では閉じない
        StartActivationListener();
    }

    // 既定の大きさ（MainWindow.xaml）が小さい画面からはみ出さないよう、主画面の作業領域に収めて中央に出す
    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        (Width, Height, MinWidth, MinHeight) = WindowFit.Fit(Width, Height, MinWidth, MinHeight, area.Width, area.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private volatile bool _closed;

    // 2 つ目の Chainlet が起動されたら（Program が合図を立てる）、このウィンドウを前に出す
    private void StartActivationListener()
    {
        if (Program.ActivateSignal is not { } signal) return;
        var thread = new Thread(() =>
        {
            try
            {
                while (signal.WaitOne())
                {
                    if (_closed) break;
                    Dispatcher.BeginInvoke(BringToFront);
                }
            }
            catch (Exception ex) when (ex is ObjectDisposedException or AbandonedMutexException)
            {
            }
        })
        { IsBackground = true, Name = "activate-listener" };
        thread.Start();
    }

    private void BringToFront()
    {
        if (_closed) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        // ほかのアプリが前面にあると Activate だけでは前に出ないことがあるので、一度だけ最前面にして戻す
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private static bool AppsUseLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return true;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    private const int DwmwaUseImmersiveDarkMode = 20;

    private bool IsDark => _theme == "dark" || (_theme != "light" && !AppsUseLightTheme());

    /// <summary>テーマ（auto / light / dark）を、ウィンドウの背景・タイトルバー・WebView2 の配色に反映する。</summary>
    private void ApplyTheme()
    {
        bool dark = IsDark;
        // tokens.css の --bg と同じ色
        var bg = dark ? System.Drawing.Color.FromArgb(0x12, 0x16, 0x1B) : System.Drawing.Color.FromArgb(0xF3, 0xF3, 0xF3);
        WebView.DefaultBackgroundColor = bg;
        Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(bg.R, bg.G, bg.B));

        MainMenu.ApplyTheme(dark);

        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != 0)
        {
            int on = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
        }

        // ページ側は prefers-color-scheme で切り替わる
        if (WebView.CoreWebView2 is { } core)
        {
            core.Profile.PreferredColorScheme = _theme switch
            {
                "dark" => CoreWebView2PreferredColorScheme.Dark,
                "light" => CoreWebView2PreferredColorScheme.Light,
                _ => CoreWebView2PreferredColorScheme.Auto,
            };
        }
    }

    private void OnThemeChanged(string theme)
    {
        _theme = theme;
        ApplyTheme();
    }

    // 「自動」のときの Windows のテーマと、ハイコントラストの切り替えに追従する
    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Accessibility) Dispatcher.BeginInvoke(ApplyTheme);
    }

    // WebView2 のブラウザとしての動作を止める設定
    private readonly WebViewGuards _guards = new();

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _service = new EngineService(Dispatcher);
            _service.ThemeChanged += OnThemeChanged;
            _service.ExitForUpdateRequested += () => Dispatcher.BeginInvoke(() => { _exitForUpdate = true; Close(); });
            StateChanged += (_, _) => { if (_service is { } sv) sv.UiVisible = WindowState != WindowState.Minimized; };
            _bridge = new Bridge(_service);
            _bridge.MenuChanged += MainMenu.Update;
            MainMenu.Invoked += _bridge.SendMenu;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.T("error.engineInit", ("reason", ex.Message)), Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        try
        {
            string userData = Path.Combine(AppPaths.Local, "WebView2");
            Directory.CreateDirectory(userData);
            // ブラウザが出す文（入力欄の検証など）の言語。切り替えは次の起動から効く
            var env = await CoreWebView2Environment.CreateAsync(null, userData, new CoreWebView2EnvironmentOptions { Language = Strings.Language });
            // ファイルのドロップは受け付けていないので、落とせる印のカーソルも出さない
            WebView.AllowExternalDrop = false;
            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
            _guards.Apply(core);
            ApplyTheme();
            _bridge?.Attach(core);

            string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (File.Exists(Path.Combine(root, "index.html")))
            {
                // エンジンの起動（ASIO の準備や前回のプロジェクトのプラグイン読み込み）は時間がかかるので、
                // 画面を読み込み終えてから始める
                void OnFirstNavigation(object? s, CoreWebView2NavigationCompletedEventArgs a)
                {
                    core.NavigationCompleted -= OnFirstNavigation;
                    if (IsActive) WebView.Focus(); // Ctrl+S などは画面で受けるので、最初から画面にフォーカスを置く
                    _service?.BeginStart();
                    _service?.BeginCheckForUpdates(TimeSpan.FromSeconds(10));
                }
                core.NavigationCompleted += OnFirstNavigation;
                // ホスト名は予約ドメイン .example にする（.local だと名前解決を待ってページの表示が約 2 秒遅れた）
                // 読めるのは同じオリジン（このアプリの画面）からだけ
                core.SetVirtualHostNameToFolderMapping(AppNavigation.Host, root, CoreWebView2HostResourceAccessKind.DenyCors);
                // 最初の言語は URL で渡す（画面が文言を読む前に、ホストへの問い合わせを待たなくてよいように）
                core.Navigate(AppNavigation.StartUrl + "?lang=" + Strings.Language);
                return;
            }
            else
            {
                _guards.InlinePage = true;
                // 色は tokens.css の --bg / --fg に合わせ、起動時の背景色から跳ねないようにする
                string colors = IsDark ? "background:#12161b;color:#e6edf3" : "background:#f3f3f3;color:#1b1b1b";
                core.NavigateToString("<html><body style=\"font-family:'Segoe UI','Yu Gothic UI',sans-serif;" + colors + ";padding:2em\">"
                    + "<h2>" + System.Net.WebUtility.HtmlEncode(Strings.T("page.noUiTitle")) + "</h2><p>"
                    + System.Net.WebUtility.HtmlEncode(Strings.T("page.noUiBody", ("path", root))) + "</p></body></html>");
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, Strings.T("webview.missing"), Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, Strings.T("webview.initFailed", ("reason", ex.Message)), Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        _service?.BeginStart(); // 画面が出せなくても OSC で使えるようにエンジンは起動する
    }

    private bool _exitForUpdate; // 更新のために閉じる（未保存の確認は画面が済ませた）

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // 未保存の変更があれば確かめる。画面（WebView2）が動かなくても閉じられるように、標準のダイアログを使う
        if (!_exitForUpdate && _service is { Modified: true } sv)
        {
            var answer = MessageBox.Show(this, Strings.T("close.unsavedQ"), Title,
                MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
            if (answer == MessageBoxResult.Cancel) { e.Cancel = true; return; }
            if (answer == MessageBoxResult.Yes)
            {
                try
                {
                    if (sv.SaveProject(false) is null) { e.Cancel = true; return; } // 保存先の選択を取り消した
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, Strings.T("error.saveFailed", ("reason", ex.Message)), Title, MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Cancel = true;
                    return;
                }
            }
        }
        _closed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _bridge?.Detach();
        _service?.Dispose();
        _service = null;
    }
}
