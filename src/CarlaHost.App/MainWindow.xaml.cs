using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace CarlaHost.App;

public partial class MainWindow : Window
{
    private EngineService? _service;
    private Bridge? _bridge;

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _service = new EngineService(Dispatcher);
            _bridge = new Bridge(_service, WebView);
            _service.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "エンジンの初期化に失敗しました:\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }

        try
        {
            string userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CarlaHostController", "WebView2");
            Directory.CreateDirectory(userData);
            var env = await CoreWebView2Environment.CreateAsync(null, userData);
            await WebView.EnsureCoreWebView2Async(env);

            var core = WebView.CoreWebView2;
#if DEBUG
            core.Settings.AreDevToolsEnabled = true;
#else
            core.Settings.AreDevToolsEnabled = false;
#endif
            _bridge?.Attach(core);

            string root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (File.Exists(Path.Combine(root, "index.html")))
            {
                core.SetVirtualHostNameToFolderMapping("app.local", root, CoreWebView2HostResourceAccessKind.Allow);
                core.Navigate("https://app.local/index.html");
            }
            else
            {
                core.NavigateToString("<html><body style=\"font-family:sans-serif;background:#1e1e1e;color:#ddd;padding:2em\">"
                    + "<h2>Web UI が見つかりません</h2><p>wwwroot/index.html がありません: "
                    + System.Net.WebUtility.HtmlEncode(root) + "</p></body></html>");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "WebView2 の初期化に失敗しました:\n" + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _bridge?.Detach();
        _service?.Dispose();
        _service = null;
    }
}
