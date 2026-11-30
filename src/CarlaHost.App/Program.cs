using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using CarlaHost.Core;
using CarlaHost.Interop;

namespace CarlaHost.App;

public static class Program
{
    // 二重起動の判定と、2 つ目から 1 つ目への「前に出て」の合図（どちらもログオン中のセッション内で共有）
    private const string InstanceMutexName = @"Local\Chainlet.SingleInstance";
    private const string ActivateEventName = @"Local\Chainlet.Activate";

    /// <summary>2 つ目が起動されたときに立つ合図。MainWindow が待ち受けてウィンドウを前に出す。</summary>
    public static EventWaitHandle? ActivateSignal { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // インストール・更新・アンインストール時に Velopack が渡す引数を処理する（該当しなければ何もしない）
        Velopack.VelopackApp.Build().Run();

        if (args.Length == 2 && args[0] == "--scan-vst3")
            return ScanVst3(args[1]); // WPF のオブジェクトは一切作らない

        // 読み込みが固まって起動し直すとき（LoadGuard）は、前のプロセスが終わるのを待ってから二重起動を判定する
        int after = Array.IndexOf(args, "--after");
        if (after >= 0 && after + 1 < args.Length && int.TryParse(args[after + 1], out int previous))
            WaitForExit(previous);

        // 2 つ目を起動すると ASIO と OSC のポートを取り合うので、動いている方を前に出して終わる
        using var mutex = new Mutex(initiallyOwned: true, InstanceMutexName, out bool first);
        if (!first)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var signal))
                    using (signal) signal.Set();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            return 0;
        }
        ActivateSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);

        InitLogging();
        var app = new App();
        app.DispatcherUnhandledException += (_, e) => AppLog.Error("未処理の例外（画面スレッド）", e.Exception);
        app.InitializeComponent();
        int code = app.Run();
        AppLog.Info("終了");
        ActivateSignal.Dispose();
        ActivateSignal = null;
        return code;
    }

    private static void WaitForExit(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.WaitForExit(15000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう終わっている
        }
    }

    private static void InitLogging()
    {
        string dir = Path.Combine(AppPaths.Local, "logs");
        AppLog.Init(dir);
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "?";
        AppLog.Info($"起動 Chainlet {version}（{AppContext.BaseDirectory}）");

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLog.Error("未処理の例外", e.ExceptionObject as Exception);
        CarlaEngine.CallbackFailed += ex => AppLog.Error("エンジンの通知の処理で例外", ex);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("未処理の例外（タスク）", e.Exception);
            e.SetObserved();
        };

        // エンジン（Carla）の標準出力・標準エラーは、画面のあるアプリでは行き先が無いのでファイルへ向ける
        try
        {
            string engineLog = Path.Combine(dir, "engine.log");
            AppLog.Rotate(engineLog);
            if (!CarlaEngine.SetLogFile(engineLog)) AppLog.Error("エンジンのログを開けませんでした: " + engineLog);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException)
        {
            AppLog.Error("エンジンのログを設定できませんでした", ex);
        }
    }

    /// <summary>VST3 の中身を読んで JSON を標準出力へ書き、すぐにプロセスを終える（アンロードでクラッシュするプラグイン対策）。</summary>
    private static int ScanVst3(string path)
    {
        bool ok;
        object payload;
        try
        {
            var classes = Vst3ClassReader.Read(path)
                .Select(c => new { name = c.Name, classId = c.ClassId, vendor = c.Vendor }).ToList();
            payload = new { ok = true, classes };
            ok = true;
        }
        catch (Exception ex)
        {
            payload = new { ok = false, error = ex.Message };
            ok = false;
        }
        using (var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
        {
            w.Write(JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            w.Flush();
        }
        Environment.Exit(ok ? 0 : 1);
        return ok ? 0 : 1;
    }
}
