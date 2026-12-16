using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using CarlaHost.Core;
using CarlaHost.Interop;
using Microsoft.Win32;

namespace CarlaHost.App;

/// <summary>Carla エンジンの操作をまとめる。すべて UI スレッドから呼ぶこと。</summary>
public sealed class EngineService : IDisposable
{
    private const int ParamActive = -2, ParamDryWet = -3, ParamVolume = -4;

    private readonly Dispatcher _dispatcher;
    private readonly CarlaEngine _engine = new();
    private readonly HighResolutionTicker _timer;
    private readonly string _settingsPath = SettingsStore.DefaultPath;
    private readonly bool _settingsWritable; // 起動時に settings.json を読めなかったら false（中身を上書きで消さない）
    private string? _settingsNotice;         // 起動時に settings.json を退避した・読めなかったことの知らせ（Start で画面に出す）
    private bool _settingsSkipLogged;

    private readonly Dictionary<(uint, uint), float> _dirtyParams = new();
    private readonly HashSet<uint> _dirtyPluginStates = new();
    private readonly HashSet<uint> _visibleUis = new();
    private bool _pluginsDirty, _engineDirty, _disposed;
    private string? _restoreFile;      // 次にエンジンが起動したら（または今すぐ）読み込むラック（一時ファイル）
    private RestoreOutcome? _lastRestore; // 直前に復元したラックの結果。ClearModified の後で ApplyRestoreOutcome が使う
    // エンジンからの通知。エンジンのスレッドから届くので溜めておき、UI スレッドの Tick（20ms ごと）でまとめて処理する。
    // 1 件ずつ BeginInvoke すると、プラグインの画面でつまみを回したときに大量に積まれ、入力と描画が待たされる
    private readonly ConcurrentQueue<EngineCallbackEventArgs> _callbacks = new();
    private readonly LoadGuard _guard = new(); // 読み込みの途中で落ちた・固まったときに、どこで止まったかを残す
    private string _currentDriver = "";
    private long _quietUntil; // これより前に届いたエンジンからの通知は「変更」に数えない（読み込み直後にプラグインが出す通知）
    private bool _inputActive = true, _outputActive = true; // ラックの入力・出力の ON/OFF。保存しない（起動のたびに ON）
    private int _runtimeTick;
    private (int Load, uint Xruns) _lastRuntime = (-1, 0);

    /// <summary>保存していない変更があるか。OSC で届いた変更は数えない（その場の操作として扱う）。</summary>
    public bool Modified { get; private set; }

    private void MarkModified()
    {
        if (Modified) return;
        Modified = true;
        _engineDirty = true;
    }

    private void ClearModified()
    {
        Modified = false;
        _quietUntil = Environment.TickCount64 + 2000;
        _engineDirty = true;
    }
    private readonly SemaphoreSlim _listGate = new(1);
    private Vst3ClassCache? _vst3Cache;

    public AppSettings Settings { get; private set; }
    public string? ProjectPath { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>BRIDGE のイベント（name, data）。UI スレッドで発火する。</summary>
    public event Action<string, object?>? EventRaised;

    /// <summary>新しい版を探して入れる。</summary>
    public UpdateService Updates { get; } = new(SourceUrl);

    /// <summary>更新のためにアプリを終えてほしいとき。ウィンドウ側が、未保存の確認をせずに閉じる（確認は画面が済ませている）。</summary>
    public event Action? ExitForUpdateRequested;

    public EngineService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        var load = SettingsStore.Open(_settingsPath);
        Settings = load.Settings;
        _settingsWritable = load.Writable;
        if (load.BackupPath is { } backup)
        {
            AppLog.Error("設定ファイルが壊れていたので退避した: " + backup);
            _settingsNotice = Strings.T("settings.brokenNotice", ("file", Path.GetFileName(backup)));
        }
        else if (!load.Writable)
        {
            AppLog.Error("設定ファイルを読めなかった: " + _settingsPath);
            _settingsNotice = Strings.T("settings.unreadableNotice");
        }
        _engine.Callback += OnEngineCallback;
        Updates.Ready += version => Raise("updateReady", new { version });
        _timer = new HighResolutionTicker(dispatcher, TimeSpan.FromMilliseconds(20), Tick);
    }

    // ---- 起動・停止 -----------------------------------------------------------------

    private bool _startRequested;
    private bool _startPending = true; // 画面の最初の getState が BeginStart より先に来ることがあるので、起動が終わるまで true

    /// <summary>
    /// エンジンの起動を UI スレッドの空き時間に予約する（2 回目以降は何もしない）。
    /// 起動とプロジェクトの読み込みは数秒かかることがあるので、画面を先に描画させるために使う。
    /// </summary>
    public void BeginStart()
    {
        if (_startRequested) return;
        _startRequested = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_disposed) return;
            try { Start(); }
            catch (Exception ex)
            {
                LastError = Strings.T("error.engineInit", ("reason", ex.Message));
                _timer.Start(); // 状態を画面へ送るため
            }
            finally { _startPending = false; _engineDirty = true; }
        });
    }

    public void Start()
    {
        // 前回の読み込みが途中で終わっていたら（落ちた・固まった）、どうするかを決める
        var recovery = Recover();
        string? last = recovery.Decision == LoadRecord.NoProject ? null : recovery.Project ?? Settings.LastProject;
        bool exists = !string.IsNullOrEmpty(last) && File.Exists(last);
        string? openError = null;
        bool skipped = false;
        using (_guard.Begin(LoadRecord.Startup, exists ? last : null))
        {
            if (exists)
            {
                // 設定もプロジェクトのものにしてから起動する（ラックは起動に成功した時点で復元される）
                try
                {
                    if (ProjectFile.HasExtension(last)) PrepareChainletProject(last!);
                    else PrepareCarxpProject(last!);
                    if (recovery.Decision == LoadRecord.SkipPlugin)
                        skipped = RackXml.RemovePlugin(_restoreFile!, recovery.PluginIndex, recovery.PluginName);
                    SetProject(last);
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    openError = ex.Message;
                }
            }
            if (recovery.Decision == LoadRecord.NoEngine)
            {
                LastError = Strings.T("error.noEngineAfterCrash");
                AppLog.Info("エンジンを起動せずに開く");
            }
            else
            {
                StartEngine();
            }
        }
        _timer.Start();
        if (_settingsNotice is { } notice) { _settingsNotice = null; Raise("error", new { message = notice }); }
        if (openError is not null) Raise("error", new { message = Strings.T("error.openProject", ("reason", openError)) });
        if (ProjectPath is not null) AppLog.Info("プロジェクトを開いた: " + ProjectPath);
        ClearModified();
        ApplyRestoreOutcome();
        if (recovery.Decision == LoadRecord.SkipPlugin && exists)
        {
            string plugin = Strings.T("recover.plugin", ("name", recovery.PluginName));
            if (skipped)
            {
                MarkModified(); // 外した状態は、保存するまでプロジェクトに残らない
                AppLog.Info($"プラグインを外して開いた: {recovery.PluginName}（{recovery.PluginIndex} 番）");
                Raise("error", new { message = Strings.T("error.pluginSkipped", ("plugin", plugin)) });
            }
            else
            {
                Raise("error", new { message = Strings.T("error.pluginNotInProject", ("plugin", plugin)) });
            }
        }
        _pluginsDirty = true;
        _engineDirty = true;
    }

    private sealed record Recovery(string? Decision, string? Project, int PluginIndex, string? PluginName);
    private static readonly Recovery NoRecovery = new(null, null, -1, null);

    /// <summary>
    /// 前回の読み込みの記録（loading.json）が残っていれば、途中で終わったということ。
    /// 固まって「終了して起動し直す」を選んでいればそのとおりにし、落ちていた場合はダイアログで聞く。
    /// </summary>
    private Recovery Recover()
    {
        var r = LoadRecordStore.Take(LoadGuard.RecordPath);
        if (r is null) return NoRecovery;
        var crash = r.Decision is null ? CrashInfo.Find(r.Pid, r.StartedUtc) : null;
        AppLog.Info("前回の読み込みが途中で終わっていた: " + LoadGuard.Summary(r)
            + (r.Decision is null ? "" : $"（選んだ対応: {r.Decision}）")
            + (crash is null ? "" : $"（Windows の記録: {crash}）"));
        if (r.Stage == "") return NoRecovery;

        string? project = r.Project is not null && File.Exists(r.Project) ? r.Project : null;
        if (r.Decision is { } decided)
        {
            return decided switch
            {
                LoadRecord.SkipPlugin when project is not null => new(decided, project, r.PluginIndex, r.PluginName),
                LoadRecord.NoEngine => new(decided, project, -1, null),
                LoadRecord.NoProject => new(decided, null, -1, null),
                _ => NoRecovery,
            };
        }

        string? detail = crash is { IsGeneric: false } ? Strings.T("recover.crashDetail", ("crash", crash.Describe())) : null;
        if (r.Stage == LoadRecord.StageEngine)
        {
            string device = LoadGuard.DeviceLabel(r);
            if (r.Operation == LoadRecord.ProbeDevice)
            {
                ChoiceDialog.Ask(Strings.T("recover.probeCrashed", ("device", device)), detail, [Strings.T("common.ok")]);
                return NoRecovery;
            }
            int a = ChoiceDialog.Ask(Strings.T("recover.deviceCrashed", ("device", device)), detail,
                [Strings.T("recover.noEngine"), Strings.T("recover.retry")]);
            AppLog.Info("前回の終了への対応: " + (a == 0 ? "エンジンを起動せずに開く" : "もう一度試す"));
            return a == 0 ? new(LoadRecord.NoEngine, project, -1, null) : NoRecovery;
        }

        string plugin = LoadGuard.PluginLabel(r);
        if (r.Operation == LoadRecord.AddPlugin || project is null)
        {
            string text = r.Operation == LoadRecord.AddPlugin
                ? Strings.T("recover.addCrashed", ("plugin", plugin))
                : Strings.T("recover.loadCrashed", ("plugin", plugin));
            ChoiceDialog.Ask(text, detail, [Strings.T("common.ok")]);
            return NoRecovery;
        }
        int c = ChoiceDialog.Ask(Strings.T("recover.projectCrashed", ("project", Path.GetFileName(project)), ("plugin", plugin)), detail,
            [Strings.T("recover.skipPlugin"), Strings.T("recover.noProject"), Strings.T("recover.openAnyway")]);
        AppLog.Info("前回の終了への対応: " + c switch { 0 => "プラグインを外して開く", 1 => "プロジェクトを開かずに起動", _ => "そのまま開く" });
        return c switch
        {
            0 => new(LoadRecord.SkipPlugin, project, r.PluginIndex, r.PluginName),
            1 => new(LoadRecord.NoProject, null, -1, null),
            _ => NoRecovery,
        };
    }

    private static string TempRackPath() => Path.Combine(Path.GetTempPath(), "chainlet-" + Guid.NewGuid().ToString("N") + ".carxp");

    /// <summary>
    /// .chainlet を読み、設定を Settings に写し、ラックを「次にエンジンが起動したら復元するもの」にする。エンジンには触らない。
    /// 読めなければ何も変えずに例外を出す。
    /// </summary>
    private void PrepareChainletProject(string path)
    {
        var file = ProjectFile.Load(path);
        string tmp = TempRackPath();
        File.WriteAllText(tmp, file.Rack);
        ReplaceRestoreFile(tmp);
        file.Settings.ApplyTo(Settings);
    }

    /// <summary>Carla の .carxp を一時ファイルに写し、次にエンジンが起動したら復元するものにする（設定は変えない）。</summary>
    private void PrepareCarxpProject(string path)
    {
        string tmp = TempRackPath();
        File.Copy(path, tmp, overwrite: true);
        ReplaceRestoreFile(tmp);
    }

    /// <summary>復元するラックを差し替える（前の一時ファイルは消す）。null で取り消す。</summary>
    private void ReplaceRestoreFile(string? tmp)
    {
        if (_restoreFile is { } old && old != tmp) TryDelete(old);
        _restoreFile = tmp;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private bool StartEngine()
    {
        string driver = Settings.Driver;
        var drivers = CarlaEngine.GetDriverNames();
        if (string.IsNullOrEmpty(driver))
            driver = drivers.Contains("WASAPI") ? "WASAPI" : drivers.FirstOrDefault() ?? "";
        _guard.Engine(driver, Settings.Device);
        if (driver == AsioDriver && !_engine.IsRunning) PrefetchAsio(drivers);
        _currentDriver = driver;

        var opts = new EngineStartOptions
        {
            ProcessMode = EngineProcessMode.ContinuousRack,
            OscEnabled = Settings.OscEnabled,
            OscTcpPort = Settings.OscTcpPort,
            OscUdpPort = Settings.OscUdpPort,
            OscLocalOnly = !Settings.OscAllowRemote,
            AudioDevice = Settings.Device, // "" は既定のデバイス（Carla は前回の値を覚えているので、毎回渡す）
            BufferSize = Settings.BufferSize,
            DriverChoosesBuffer = driver == AsioDriver, // 既定のとき、ASIO はドライバの設定値で開く
            SampleRate = Settings.SampleRate,
        };
        string clientName = AppSettings.IsValidClientName(Settings.ClientName) ? Settings.ClientName : AppSettings.DefaultClientName;
        // サンプルレート「既定」のとき：Carla の既定 44100Hz は WASAPI 共有モードの 48000Hz 専用デバイスで失敗するため、
        // 48000 → 44100 の順に試す。
        int?[] rates = Settings.SampleRate is { } sr ? [sr] : [48000, 44100];
        bool ok = false;
        foreach (var rate in rates)
        {
            ok = _engine.Start(driver, clientName, opts with { SampleRate = rate });
            if (ok) break;
        }
        LastError = ok ? null : _engine.LastError;
        if (ok)
        {
            AppLog.Info($"エンジン起動: {driver} / {(string.IsNullOrEmpty(Settings.Device) ? "既定デバイス" : Settings.Device)} / {_engine.SampleRate} Hz / {_engine.BufferSize} samples");
            RestorePendingProject();
            ApplyRouting();
            // 入力・出力の ON/OFF はエンジン側が覚えていて、音が出る前から効く（ここで入れ直さなくてよい）
            _quietUntil = Environment.TickCount64 + 2000;
            _lastRuntime = (-1, 0);
        }
        else
        {
            AppLog.Error($"エンジンを起動できません: {driver} / {Settings.Device} : {LastError}");
        }
        return ok;
    }

    /// <summary>復元の結果。Failed：ラックを読めなかった（壊れている・取り消した）。Missing：読み込めなかったプラグインの数。</summary>
    private sealed record RestoreOutcome(bool Failed, int Missing);

    /// <summary>
    /// 復元するラックがあれば読み込む。結果は _lastRestore に残し、呼び出し元が ClearModified の後で ApplyRestoreOutcome に渡す。
    /// Carla はプラグインが 1 つ読めないだけなら黙って飛ばすので、ファイルの Plugin 要素の数と比べる。
    /// </summary>
    private void RestorePendingProject()
    {
        if (_restoreFile is null) return;
        string f = _restoreFile;
        _restoreFile = null;
        if (!File.Exists(f)) return;
        int expected = RackXml.CountPlugins(f);
        uint before = _engine.PluginCount;
        bool ok = _engine.LoadProject(f);
        int loaded = (int)_engine.PluginCount - (int)before;
        _lastRestore = new RestoreOutcome(!ok, ok && expected > loaded ? expected - loaded : 0);
        if (!ok)
        {
            AppLog.Error("ラックを復元できません: " + _engine.LastError);
            Raise("error", new { message = Strings.T("error.restoreFailed", ("reason", _engine.LastError)) });
        }
        TryDelete(f);
    }

    /// <summary>
    /// 直前の復元の結果を反映する（ClearModified の後に呼ぶ）。
    /// 読めなかったら、空や途中のラックで元のファイルを上書きしないよう、保存先を外す。
    /// 足りないプラグインがあれば、保存するとプロジェクトからも外れることを知らせ、未保存にする。
    /// </summary>
    private void ApplyRestoreOutcome()
    {
        var r = _lastRestore;
        _lastRestore = null;
        if (r is null) return;
        if (r.Failed)
        {
            if (ProjectPath is not null)
            {
                AppLog.Info("ラックを復元できなかったので、保存先を外した: " + ProjectPath);
                SetProject(null);
            }
            return;
        }
        if (r.Missing > 0)
        {
            MarkModified();
            AppLog.Info($"読み込めなかったプラグイン: {r.Missing} 個");
            Raise("error", new { message = Strings.N("error.pluginsMissing", r.Missing) });
        }
    }

    /// <summary>設定のチャンネルをラックの入出力につなぐ。失敗しても呼び出し元は失敗させず、error イベントで知らせる。</summary>
    private void ApplyRouting()
    {
        if (!_engine.IsRunning) return;
        if (!_engine.SetRackAudioRouting(Settings.InputLeft, Settings.InputRight, Settings.OutputLeft, Settings.OutputRight))
            Raise("error", new { message = Strings.T("error.routingFailed", ("reason", _engine.LastError)) });
    }

    public AppSettings SetAudioRouting(int inputLeft, int inputRight, int outputLeft, int outputRight)
    {
        RequireStarted();
        if ((Settings.InputLeft, Settings.InputRight, Settings.OutputLeft, Settings.OutputRight) != (inputLeft, inputRight, outputLeft, outputRight))
            MarkModified();
        Settings.InputLeft = inputLeft;
        Settings.InputRight = inputRight;
        Settings.OutputLeft = outputLeft;
        Settings.OutputRight = outputRight;
        SaveSettings();
        ApplyRouting();
        return Settings;
    }

    /// <summary>テーマが変わったとき（値は "auto" / "light" / "dark"）。ウィンドウ側が配色とタイトルバーに反映する。</summary>
    public event Action<string>? ThemeChanged;

    public AppSettings SetTheme(string theme)
    {
        if (theme is not ("auto" or "light" or "dark")) throw new ArgumentException(Strings.T("error.badTheme"));
        Settings.Theme = theme;
        SaveSettings();
        ThemeChanged?.Invoke(theme);
        return Settings;
    }

    /// <summary>
    /// 画面とダイアログの言語を切り替えて保存する（"auto" / "ja" / "en"）。auto は Windows の表示言語から決める。
    /// 返す Language は決まった言語。画面はその言語の文言を読み込む。
    /// </summary>
    public LanguageDto SetLanguage(string language)
    {
        if (language != "auto" && !Strings.Languages.Contains(language))
            throw new ArgumentException(Strings.T("error.badLanguage", ("languages", "auto / " + string.Join(" / ", Strings.Languages))));
        Settings.Language = language;
        SaveSettings();
        Strings.Use(Strings.Resolve(language));
        return new LanguageDto(Settings, Strings.Language);
    }

    private void StopEngine()
    {
        if (!_engine.IsRunning) return;
        _engine.SetAboutToClose();
        _engine.Stop();
        _visibleUis.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Dispose();
        try { StopEngine(); } catch { }
        _engine.Dispose();
        _guard.Dispose();
        ReplaceRestoreFile(null); // 復元しないまま終わる一時ラックを残さない
    }

    // ---- 定期処理・コールバック -----------------------------------------------------

    private void Tick()
    {
        if (_disposed) return;
        _engine.Idle();
        DrainCallbacks();
        PollRackActive();
        Flush();
        FlushLevels();
        FlushRuntime();
    }

    // 入力・出力の ON/OFF は OSC でも変わるので、エンジンの値を見て画面に知らせる
    private void PollRackActive()
    {
        if (!_engine.IsRunning) return;
        bool input = _engine.GetRackActive(true), output = _engine.GetRackActive(false);
        if (input == _inputActive && output == _outputActive) return;
        _inputActive = input;
        _outputActive = output;
        _engineDirty = true;
    }

    /// <summary>ラックの入力（target = "input"）または出力（"output"）を ON/OFF する。OFF は無音。</summary>
    public void SetRackActive(string target, bool active)
    {
        if (target is not ("input" or "output")) throw new ArgumentException(Strings.T("error.badTarget"));
        RequireRunning();
        bool isInput = target == "input";
        if (!_engine.SetRackActive(isInput, active)) throw new InvalidOperationException(Strings.T("error.toggleFailed"));
        if (isInput) _inputActive = active; else _outputActive = active;
        _engineDirty = true;
    }

    /// <summary>処理負荷（%）と音切れの回数を、約 1 秒ごとに、変わっていれば送る。</summary>
    private void FlushRuntime()
    {
        if (++_runtimeTick < 50) return;
        _runtimeTick = 0;
        if (!_engine.IsRunning || !UiVisible) return;
        var (load, xruns) = _engine.GetRuntimeInfo();
        var cur = ((int)Math.Round(load), xruns);
        if (cur == _lastRuntime) return;
        _lastRuntime = cur;
        Raise("runtime", new { load = cur.Item1, xruns });
    }

    public void ClearXruns()
    {
        RequireRunning();
        _engine.ClearXruns();
        _lastRuntime = (-1, 0);
    }

    /// <summary>画面が見えているか。最小化中は false にして、音量ゲージの値を送らない。</summary>
    public bool UiVisible { get; set; } = true;

    private readonly float[] _peakBuf = new float[4];
    private int _levelTick;
    private bool _levelsSilent;

    /// <summary>
    /// 音量ゲージ用のピーク値を送る（Tick の 2 回に 1 回 = 約 25 回/秒）。値は前回読んでからの最大値（線形 0〜1）。
    /// 無音が続く間は、0 を 1 回送ったあと送らない。
    /// </summary>
    private void FlushLevels()
    {
        if ((++_levelTick & 1) != 0 || !_engine.IsRunning || !UiVisible) return;
        Span<float> b = _peakBuf;
        _engine.ReadRackPeaks(b);
        float[] rack = [b[0], b[1], b[2], b[3]];
        bool any = b[0] > 0 || b[1] > 0 || b[2] > 0 || b[3] > 0;
        uint count = _engine.PluginCount;
        var plugins = new float[count][];
        for (uint i = 0; i < count; i++)
        {
            _engine.ReadPeaks(i, b);
            plugins[i] = [b[2], b[3]]; // 出力 L/R
            any |= b[2] > 0 || b[3] > 0;
        }
        if (!any && _levelsSilent) return;
        _levelsSilent = !any;
        Raise("levels", new { rack, plugins });
    }

    private void Flush()
    {
        if (_engineDirty) { _engineDirty = false; Raise("engineState", GetEngineState()); }
        if (_pluginsDirty)
        {
            _pluginsDirty = false;
            _dirtyParams.Clear();
            _dirtyPluginStates.Clear();
            Raise("pluginsChanged", GetPlugins());
            return;
        }
        if (_dirtyParams.Count > 0)
        {
            var items = _dirtyParams.ToArray();
            _dirtyParams.Clear();
            foreach (var ((pid, paramId), value) in items)
            {
                if (pid >= _engine.PluginCount) continue;
                // 画面に出すのは有効な入力パラメータだけ。出力（メーターなど）は ParamText（プラグインの呼び出し）も送信もしない
                var info = _engine.GetParameterInfo(pid, paramId);
                if (info is null || info.Type != ParameterType.Input || !info.Hints.HasFlag(ParameterHints.IsEnabled)) continue;
                Raise("parameterChanged", new { pluginId = pid, paramId, value, text = ParamText(pid, paramId, value) });
            }
        }
        if (_dirtyPluginStates.Count > 0)
        {
            var ids = _dirtyPluginStates.ToArray();
            _dirtyPluginStates.Clear();
            foreach (var pid in ids)
                if (pid < _engine.PluginCount) Raise("pluginStateChanged", PluginState(pid));
        }
    }

    private void OnEngineCallback(object? sender, EngineCallbackEventArgs e)
    {
        // エンジンのスレッドから呼ばれることがある。UI スレッドへ移して処理する
        if (_disposed) return;
        // プロジェクトの読み込み中は、エンジンの呼び出しの途中で同期的に届く。その場で記録する
        if (e.Action == EngineCallbackOpcode.ProjectLoadPluginStarted)
        {
            _guard.Plugin(e.Value1, e.ValueString);
            return;
        }
        _callbacks.Enqueue(e);
    }

    /// <summary>溜まっている通知を処理する。Tick のほか、通知に頼る操作（プラグインの削除）の直後にも呼ぶ。</summary>
    private void DrainCallbacks()
    {
        while (_callbacks.TryDequeue(out var e)) HandleCallback(e);
    }

    private void HandleCallback(EngineCallbackEventArgs e)
    {
        if (_disposed) return;
        switch (e.Action)
        {
            case EngineCallbackOpcode.PluginRemoved:
                ShiftVisibleAfterRemove(e.PluginId);
                _pluginsDirty = true;
                break;
            case EngineCallbackOpcode.PluginAdded:
            case EngineCallbackOpcode.PluginRenamed:
            case EngineCallbackOpcode.ReloadAll:
                _pluginsDirty = true;
                break;
            case EngineCallbackOpcode.ParameterValueChanged:
                if (e.Value1 >= 0) _dirtyParams[(e.PluginId, (uint)e.Value1)] = e.ValueFloat;
                else if (e.Value1 is ParamActive or ParamDryWet or ParamVolume) _dirtyPluginStates.Add(e.PluginId);
                NoteEngineChange(e);
                break;
            case EngineCallbackOpcode.UiStateChanged:
                if (e.Value1 == 1) _visibleUis.Add(e.PluginId); else _visibleUis.Remove(e.PluginId);
                _dirtyPluginStates.Add(e.PluginId);
                break;
            case EngineCallbackOpcode.Error:
                Raise("error", new { message = e.ValueString ?? "" });
                break;
            case EngineCallbackOpcode.EngineStarted:
            case EngineCallbackOpcode.EngineStopped:
                _engineDirty = true;
                break;
        }
    }

    // プラグイン画面などから届いた変更を「未保存の変更」に数える。
    // OSC で届いたもの、読み込み直後の通知、出力パラメータ（メーターなど）は数えない
    private void NoteEngineChange(EngineCallbackEventArgs e)
    {
        if (Modified || e.FromOsc || Environment.TickCount64 < _quietUntil) return;
        if (e.Value1 >= 0)
        {
            if (e.PluginId >= _engine.PluginCount) return;
            if (_engine.GetParameterInfo(e.PluginId, (uint)e.Value1)?.Type != ParameterType.Input) return;
        }
        else if (e.Value1 is not (ParamActive or ParamDryWet or ParamVolume)) return;
        MarkModified();
    }

    private void ShiftVisibleAfterRemove(uint removed)
    {
        var shifted = _visibleUis.Where(i => i != removed).Select(i => i > removed ? i - 1 : i).ToList();
        _visibleUis.Clear();
        foreach (var i in shifted) _visibleUis.Add(i);
    }

    // ログ用：日本語を \uXXXX にせず、1行で書く
    private static readonly JsonSerializerOptions LogJson = new(SettingsStore.Json)
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private void Raise(string name, object? data)
    {
        if (name == "error") AppLog.Error("画面に出したエラー: " + JsonSerializer.Serialize(data, LogJson));
        EventRaised?.Invoke(name, data);
    }

    // ---- 状態の組み立て -------------------------------------------------------------

    public EngineStateDto GetEngineState()
    {
        bool running = _engine.IsRunning;
        return new EngineStateDto(
            running, _currentDriver.Length > 0 ? _currentDriver : Settings.Driver, Settings.Device,
            running ? _engine.SampleRate : 0, running ? (int)_engine.BufferSize : 0, Settings.ClientName,
            new OscDto(Settings.OscEnabled, Settings.OscTcpPort, Settings.OscUdpPort,
                running ? _engine.OscUrlTcp : null, running ? _engine.OscUrlUdp : null),
            ProjectPath, LastError,
            running ? _engine.AudioInputCount : 0, running ? _engine.AudioOutputCount : 0, _startPending,
            running ? _engine.GetExternalAudioPortNames(true) : [], running ? _engine.GetExternalAudioPortNames(false) : [],
            Modified, _inputActive, _outputActive);
    }

    private string ParamText(uint pid, uint paramId, double value)
    {
        string t = _engine.GetParameterText(pid, paramId);
        return string.IsNullOrEmpty(t) ? value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : t;
    }

    private static string TypeName(PluginType t) => t switch
    {
        PluginType.Vst2 => "VST2",
        PluginType.Vst3 => "VST3",
        PluginType.Clap => "CLAP",
        PluginType.Lv2 => "LV2",
        PluginType.Internal => "Internal",
        _ => t.ToString().ToUpperInvariant(),
    };

    private object PluginState(uint pid) => new
    {
        pluginId = pid,
        active = _engine.GetInternalParameterValue(pid, ParamActive) >= 0.5f,
        volume = _engine.GetInternalParameterValue(pid, ParamVolume),
        dryWet = _engine.GetInternalParameterValue(pid, ParamDryWet),
        uiVisible = _visibleUis.Contains(pid),
    };

    private PluginDto? BuildPlugin(uint pid)
    {
        var info = _engine.GetPluginInfo(pid);
        if (info is null) return null;
        var ps = new List<ParameterDto>();
        uint count = _engine.GetParameterCount(pid);
        for (uint i = 0; i < count; i++)
        {
            var p = _engine.GetParameterInfo(pid, i);
            if (p is null || p.Type != ParameterType.Input || !p.Hints.HasFlag(ParameterHints.IsEnabled)) continue;
            float v = _engine.GetParameterValue(pid, i);
            ps.Add(new ParameterDto((int)i, p.Name, p.Unit, ParamText(pid, i, v), v, p.Min, p.Max, p.Default, p.Step,
                p.Hints.HasFlag(ParameterHints.IsBoolean), p.Hints.HasFlag(ParameterHints.IsInteger),
                p.Hints.HasFlag(ParameterHints.IsAutomatable)));
        }
        return new PluginDto((int)pid, info.Name, info.Label, info.Maker, TypeName(info.Type), info.Filename,
            info.Hints.HasFlag(PluginHints.HasCustomUi), _visibleUis.Contains(pid),
            _engine.GetInternalParameterValue(pid, ParamActive) >= 0.5f,
            _engine.GetInternalParameterValue(pid, ParamVolume),
            _engine.GetInternalParameterValue(pid, ParamDryWet), ps);
    }

    // 操作の応答としてプラグイン一覧を返す。操作中に溜まったエンジンの通知を先に処理し、
    // 次の Tick で同じ一覧をもう一度作って送らないように、変更の印を消してから作る
    private List<PluginDto> PluginsReply()
    {
        DrainCallbacks();
        _pluginsDirty = false;
        _dirtyParams.Clear();
        _dirtyPluginStates.Clear();
        return GetPlugins();
    }

    public List<PluginDto> GetPlugins()
    {
        var list = new List<PluginDto>();
        if (!_engine.IsRunning) return list;
        uint n = _engine.PluginCount;
        for (uint i = 0; i < n; i++)
            if (BuildPlugin(i) is { } p) list.Add(p);
        return list;
    }

    // ---- ブリッジから呼ばれる操作 ---------------------------------------------------

    public object GetState()
    {
        _lastRuntime = (-1, 0); // 画面が読み込み直されたら、負荷と音切れを送り直す
        return new { engine = GetEngineState(), settings = Settings, plugins = GetPlugins(), app = new { version = AppVersion, sourceUrl = SourceUrl }, update = Updates.ReadyVersion is { } v ? new { version = v } : null };
    }

    public const string SourceUrl = "https://github.com/tokage-works/chainlet";

    /// <summary>起動が落ち着いたころに、新しい版を 1 回だけ探す（設定で切っていれば何もしない）。UI スレッドから呼ぶ。</summary>
    public async void BeginCheckForUpdates(TimeSpan delay)
    {
        if (!Settings.CheckForUpdates || !Updates.Enabled) return;
        try
        {
            await Task.Delay(delay);
            if (_disposed) return;
            await Updates.CheckAsync();
        }
        catch (Exception ex)
        {
            AppLog.Error("更新の確認に失敗しました", ex);
        }
    }

    /// <summary>ダウンロード済みの新しい版を入れて起動し直す。未保存の変更の確認は、画面が先に済ませる。</summary>
    public void ApplyUpdate()
    {
        if (!Updates.ApplyAfterExit()) throw new InvalidOperationException(Strings.T("error.noUpdate"));
        ExitForUpdateRequested?.Invoke();
    }

    public static string AppVersion => typeof(EngineService).Assembly.GetName().Version?.ToString(3) ?? "?";

    // 同梱のライセンス文書を、既定のアプリ（メモ帳など）で開く
    public void OpenDocument(string name)
    {
        string file = name switch
        {
            "license" => "LICENSE.txt",
            "notices" => "THIRD-PARTY-NOTICES.txt",
            _ => throw new InvalidOperationException(Strings.T("error.unknownDocument", ("name", name))),
        };
        string path = Path.Combine(AppContext.BaseDirectory, file);
        if (!File.Exists(path)) throw new InvalidOperationException(Strings.T("error.fileNotFound", ("path", path)));
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    /// <summary>「このアプリについて」のリンクを既定のブラウザで開く。開けるのはここに書いたものだけ（画面からは URL を受け取らない）。</summary>
    public void OpenLink(string name)
    {
        string url = name switch
        {
            "site" => "https://tokage-lab.com/",
            "repository" => SourceUrl,
            "x" => "https://x.com/vrctokage",
            "booth" => "https://tokageworks.booth.pm/",
            _ => throw new InvalidOperationException(Strings.T("error.unknownLink", ("name", name))),
        };
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    public List<DriverDto> ListDrivers()
    {
        var names = CarlaEngine.GetDriverNames();
        var list = new List<DriverDto>();
        for (int i = 0; i < names.Count; i++)
            list.Add(new DriverDto(i, names[i], names[i] == AsioDriver ? AsioDeviceNames((uint)i) : [.. CarlaEngine.GetDriverDeviceNames((uint)i)]));
        return list;
    }

    public DeviceInfoDto? GetDeviceInfo(int driverIndex, string device)
    {
        var names = CarlaEngine.GetDriverNames();
        if (driverIndex < 0 || driverIndex >= names.Count) throw new ArgumentException(Strings.T("error.badDriverIndex", ("index", driverIndex)));
        bool asio = names[driverIndex] == AsioDriver;
        if (asio && AsioRunning)
            return _asioInfo.TryGetValue(device, out var cached) ? cached : null;
        DeviceInfoDto? info;
        using (_guard.Begin(LoadRecord.ProbeDevice))
        {
            _guard.Engine(names[driverIndex], device);
            info = QueryDeviceInfo((uint)driverIndex, device);
        }
        if (asio) _asioInfo[device] = info;
        return info;
    }

    // ASIO のドライバはプロセス内で同時に 1 つしか読み込めない。ASIO で動作中にデバイスを調べると
    // 動作中のドライバが外れて音が止まり、エンジンを止めるときに戻らなくなる。動作中はキャッシュを返す。
    private const string AsioDriver = "ASIO";
    private List<string>? _asioDevices;
    private readonly Dictionary<string, DeviceInfoDto?> _asioInfo = new(StringComparer.Ordinal);

    private bool AsioRunning => _currentDriver == AsioDriver && _engine.IsRunning;

    private List<string> AsioDeviceNames(uint driverIndex)
    {
        if (AsioRunning)
            return _asioDevices is { } c ? [.. c] : string.IsNullOrEmpty(Settings.Device) ? [] : [Settings.Device];
        _asioDevices = [.. CarlaEngine.GetDriverDeviceNames(driverIndex)];
        return [.. _asioDevices];
    }

    private static DeviceInfoDto? QueryDeviceInfo(uint driverIndex, string device)
    {
        var info = CarlaEngine.GetDriverDeviceInfo(driverIndex, device);
        return info is null ? null : new DeviceInfoDto([.. info.BufferSizes], [.. info.SampleRates]);
    }

    /// <summary>ASIO で起動する直前（ドライバ未使用のとき）に、設定画面用のデバイス一覧と使うデバイスの情報を読んでおく。</summary>
    private void PrefetchAsio(IReadOnlyList<string> drivers)
    {
        int index = -1;
        for (int i = 0; i < drivers.Count; i++)
            if (drivers[i] == AsioDriver) { index = i; break; }
        if (index < 0) return;
        AsioDeviceNames((uint)index);
        string device = Settings.Device ?? "";
        _asioInfo[device] = QueryDeviceInfo((uint)index, device);
    }

    public EngineStateDto ApplyAudioSettings(AppSettings s)
    {
        RequireStarted();
        var previous = Settings.Clone(); // 適用の途中で失敗したら戻す（エンジンは前の設定のまま動いているため）
        var before = ProjectSettings.From(Settings);
        Settings.Driver = s.Driver;
        Settings.Device = s.Device;
        Settings.SampleRate = s.SampleRate;
        Settings.BufferSize = s.BufferSize;
        Settings.OscEnabled = s.OscEnabled;
        Settings.OscTcpPort = s.OscTcpPort;
        Settings.OscUdpPort = s.OscUdpPort;
        Settings.OscAllowRemote = s.OscAllowRemote;
        Settings.ClientName = s.ClientName;
        Settings.Normalize();

        try
        {
            using var guard = _guard.Begin(LoadRecord.ApplyAudio, ProjectPath);
            if (_engine.IsRunning)
            {
                if (_engine.PluginCount > 0)
                {
                    string tmp = TempRackPath();
                    if (!_engine.SaveProject(tmp)) throw new InvalidOperationException(Strings.T("error.tempSaveFailed", ("reason", _engine.LastError)));
                    ReplaceRestoreFile(tmp);
                }
                StopEngine();
            }
            StartEngine();
        }
        catch
        {
            Settings = previous;
            throw;
        }
        SaveSettings();
        if (before != ProjectSettings.From(Settings)) MarkModified(); // プロジェクトに入る設定が変わった
        ApplyRestoreOutcome();
        _pluginsDirty = true;
        _engineDirty = false;
        var state = GetEngineState();
        Raise("engineState", state);
        return state;
    }

    public void SaveSettings()
    {
        if (!_settingsWritable)
        {
            if (!_settingsSkipLogged) AppLog.Info("起動時に設定ファイルを読めなかったので、設定を保存しない");
            _settingsSkipLogged = true;
            return;
        }
        SettingsStore.Save(_settingsPath, Settings);
    }

    public async Task<List<PluginFile>> ListPluginFilesAsync()
    {
        var folders = Settings.PluginFolders.ToList();
        await _listGate.WaitAsync();
        try
        {
            return await Task.Run(async () =>
            {
                var files = PluginFileScanner.Scan(folders);
                _vst3Cache ??= Vst3ClassCache.Load(Vst3CachePath);
                return await PluginCatalog.ExpandAsync(files, _vst3Cache, ScanVst3Async);
            });
        }
        finally
        {
            _listGate.Release();
        }
    }

    private static string Vst3CachePath => Path.Combine(AppPaths.Local, "vst3-classes.json");

    private static readonly JsonSerializerOptions ScanJson = new(JsonSerializerDefaults.Web);

    private sealed record ScanOutput(bool Ok, List<Vst3ClassEntry>? Classes, string? Error);

    /// <summary>VST3 の中身を別プロセス（--scan-vst3）で読む。プラグインのクラッシュや停止から本体を守るため。</summary>
    private static async Task<Vst3ScanResult> ScanVst3Async(string path, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        psi.ArgumentList.Add("--scan-vst3");
        psi.ArgumentList.Add(path);
        try
        {
            using var proc = Process.Start(psi);
            if (proc is null) return new Vst3ScanResult(false, new(), "起動できません");
            ChildProcessJob.Assign(proc); // Chainlet が終わったら、固まっていても一緒に止める
            var stdout = proc.StandardOutput.ReadToEndAsync(ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return new Vst3ScanResult(false, new(), "timeout");
            }
            string text = await stdout;
            if (string.IsNullOrWhiteSpace(text)) return new Vst3ScanResult(false, new(), "出力がありません（終了コード " + proc.ExitCode + "）");
            try
            {
                var o = JsonSerializer.Deserialize<ScanOutput>(text, ScanJson);
                if (o is null) return new Vst3ScanResult(false, new(), "出力を解釈できません");
                return new Vst3ScanResult(o.Ok, o.Classes ?? new(), o.Error);
            }
            catch (JsonException)
            {
                return new Vst3ScanResult(false, new(), "出力を解釈できません");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new Vst3ScanResult(false, new(), ex.Message);
        }
    }

    public AppSettings SetPluginFolders(IEnumerable<string> folders)
    {
        Settings.PluginFolders = folders.Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SaveSettings();
        return Settings;
    }

    public string? BrowseFolder()
    {
        var dlg = new OpenFolderDialog { Title = Strings.T("dialog.choosePluginFolder") };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    /// <summary>
    /// 起動の途中（前回の終了への対応を聞くダイアログを出している間など）は、状態を変える要求を断る。
    /// モーダルのダイアログの間も画面からの要求は処理されるため。
    /// </summary>
    private void RequireStarted()
    {
        if (_startPending) throw new InvalidOperationException(Strings.T("error.starting"));
    }

    private void RequireRunning()
    {
        if (!_engine.IsRunning) throw new InvalidOperationException(LastError is null ? Strings.T("error.engineStopped") : Strings.T("error.engineStoppedReason", ("reason", LastError)));
    }

    private void CheckPlugin(int id)
    {
        RequireRunning();
        if (id < 0 || id >= _engine.PluginCount) throw new ArgumentException(Strings.T("error.badPluginId", ("id", id)));
    }

    public List<PluginDto> AddPlugin(string path, string type, string? label)
    {
        RequireRunning();
        PluginType t = type.ToUpperInvariant() switch
        {
            "VST2" => PluginType.Vst2,
            "VST3" => PluginType.Vst3,
            "CLAP" => PluginType.Clap,
            _ => throw new ArgumentException(Strings.T("error.badPluginType", ("type", type))),
        };
        bool added;
        using (_guard.Begin(LoadRecord.AddPlugin))
        {
            _guard.Plugin(-1, string.IsNullOrEmpty(label) ? Path.GetFileNameWithoutExtension(path) : label);
            added = _engine.AddPlugin(t, path, null, label);
        }
        if (!added)
        {
            AppLog.Error($"プラグインを追加できません: {type} {path} {label} : {_engine.LastError}");
            throw new InvalidOperationException(_engine.LastError ?? Strings.T("error.addFailed"));
        }
        MarkModified();
        _pluginsDirty = true;
        return PluginsReply();
    }

    public List<PluginDto>? AddPluginFromDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = Strings.T("dialog.choosePlugin"),
            Filter = Strings.T("dialog.pluginFiles") + " (*.vst3;*.clap;*.dll)|*.vst3;*.clap;*.dll|VST3 (*.vst3)|*.vst3|CLAP (*.clap)|*.clap|VST2 (*.dll)|*.dll",
        };
        if (dlg.ShowDialog() != true) return null;
        string type = Path.GetExtension(dlg.FileName).ToLowerInvariant() switch
        {
            ".vst3" => "VST3",
            ".clap" => "CLAP",
            ".dll" => "VST2",
            _ => throw new ArgumentException(Strings.T("error.badExtension")),
        };
        return AddPlugin(dlg.FileName, type, null);
    }

    public List<PluginDto> RemovePlugin(int pluginId)
    {
        CheckPlugin(pluginId);
        if (!_engine.RemovePlugin((uint)pluginId)) throw new InvalidOperationException(Strings.T("error.removeFailed", ("reason", _engine.LastError)));
        DrainCallbacks(); // 削除の通知（画面を開いているプラグインの番号のずれ直し）を、応答を作る前に処理する
        MarkModified();
        _pluginsDirty = true;
        return PluginsReply();
    }

    public List<PluginDto> MovePlugin(int pluginId, int toIndex)
    {
        CheckPlugin(pluginId);
        int last = (int)_engine.PluginCount - 1;
        toIndex = Math.Clamp(toIndex, 0, last);
        int cur = pluginId;
        try
        {
            while (cur != toIndex)
            {
                int next = cur < toIndex ? cur + 1 : cur - 1;
                if (!_engine.SwitchPlugins((uint)cur, (uint)next))
                    throw new InvalidOperationException(Strings.T("error.moveFailed", ("reason", _engine.LastError)));
                // 表示中 UI の位置も入れ替える
                bool a = _visibleUis.Contains((uint)cur), b = _visibleUis.Contains((uint)next);
                _visibleUis.Remove((uint)cur); _visibleUis.Remove((uint)next);
                if (a) _visibleUis.Add((uint)next);
                if (b) _visibleUis.Add((uint)cur);
                cur = next;
            }
        }
        finally
        {
            // 途中で失敗しても、そこまでの入れ替えを画面へ送る
            if (cur != pluginId) MarkModified();
            _pluginsDirty = true;
        }
        return PluginsReply();
    }

    public string SetParameter(int pluginId, int paramId, float value)
    {
        CheckPlugin(pluginId);
        RequireFinite(value);
        if (paramId < 0 || paramId >= _engine.GetParameterCount((uint)pluginId)) throw new ArgumentException(Strings.T("error.badParamId", ("id", paramId)));
        _engine.SetParameterValue((uint)pluginId, (uint)paramId, value);
        MarkModified();
        return ParamText((uint)pluginId, (uint)paramId, value);
    }

    public void SetActive(int pluginId, bool active) { CheckPlugin(pluginId); _engine.SetActive((uint)pluginId, active); MarkModified(); }

    /// <summary>音量の範囲（Carla の内部パラメータ。1.27 = 127 %）。</summary>
    public const float MaxVolume = 1.27f;

    public void SetVolume(int pluginId, float value)
    {
        CheckPlugin(pluginId);
        RequireFinite(value);
        _engine.SetVolume((uint)pluginId, Math.Clamp(value, 0f, MaxVolume));
        MarkModified();
    }

    public void SetDryWet(int pluginId, float value)
    {
        CheckPlugin(pluginId);
        RequireFinite(value);
        _engine.SetDryWet((uint)pluginId, Math.Clamp(value, 0f, 1f));
        MarkModified();
    }

    private static void RequireFinite(float value)
    {
        if (!float.IsFinite(value)) throw new ArgumentException(Strings.T("error.notNumber"));
    }

    public void ShowPluginUi(int pluginId, bool show)
    {
        CheckPlugin(pluginId);
        var info = _engine.GetPluginInfo((uint)pluginId);
        if (info is null || !info.Hints.HasFlag(PluginHints.HasCustomUi))
            throw new InvalidOperationException(Strings.T("error.noCustomUi"));
        _engine.ShowCustomUi((uint)pluginId, show);
        // ホストから開閉したときは UI_STATE_CHANGED が来ないプラグインがあるため、ここで状態を反映する
        // （ユーザーがプラグイン画面を閉じた場合はコールバックで更新される）
        if (show) _visibleUis.Add((uint)pluginId); else _visibleUis.Remove((uint)pluginId);
        _dirtyPluginStates.Add((uint)pluginId);
    }

    public string? SaveProject(bool saveAs)
    {
        RequireStarted();
        // エンジンが止まっていても（デバイスを開けなかった後）、復元を待っているラックがあればそれを保存する。
        // 保存できないと、閉じるときに未保存の変更が失われるため
        string? pending = _engine.IsRunning ? null : _restoreFile;
        if (pending is null) RequireRunning();
        string? path = ProjectPath;
        // 保存は常に .chainlet（設定も入る）。.carxp を開いている場合は保存先を選び直す
        if (saveAs || string.IsNullOrEmpty(path) || !ProjectFile.HasExtension(path))
        {
            var dlg = new SaveFileDialog
            {
                Title = Strings.T("dialog.saveProject"),
                Filter = Strings.T("dialog.chainletProjects") + " (*.chainlet)|*.chainlet",
                DefaultExt = ProjectFile.Extension,
                AddExtension = true,
                FileName = string.IsNullOrEmpty(path) ? "project" + ProjectFile.Extension
                    : Path.ChangeExtension(Path.GetFileName(path), ProjectFile.Extension),
            };
            if (!string.IsNullOrEmpty(path) && Path.GetDirectoryName(path) is { Length: > 0 } dir && Directory.Exists(dir))
                dlg.InitialDirectory = dir;
            if (dlg.ShowDialog() != true) return null;
            path = dlg.FileName;
        }
        if (pending is not null)
        {
            ProjectFile.Save(path, new ProjectFile { Settings = ProjectSettings.From(Settings), Rack = File.ReadAllText(pending) });
        }
        else
        {
            // エンジンはファイルにしか保存できないので、一時ファイルに書かせて中身を取り込む
            string tmp = TempRackPath();
            try
            {
                if (!_engine.SaveProject(tmp)) throw new InvalidOperationException(Strings.T("error.saveFailed", ("reason", _engine.LastError)));
                ProjectFile.Save(path, new ProjectFile { Settings = ProjectSettings.From(Settings), Rack = File.ReadAllText(tmp) });
            }
            finally
            {
                TryDelete(tmp);
            }
        }
        SetProject(path);
        ClearModified();
        AppLog.Info("プロジェクトを保存した: " + path);
        return path;
    }

    public object? OpenProject()
    {
        var dlg = new OpenFileDialog
        {
            Title = Strings.T("dialog.openProject"),
            Filter = Strings.T("dialog.projects") + " (*.chainlet;*.carxp)|*.chainlet;*.carxp|"
                + Strings.T("dialog.chainletProjects") + " (*.chainlet)|*.chainlet|"
                + Strings.T("dialog.carlaProjects") + " (*.carxp)|*.carxp",
        };
        if (dlg.ShowDialog() != true) return null;
        string path = dlg.FileName;
        RequireStarted();
        using var guard = _guard.Begin(LoadRecord.OpenProject, path);

        if (ProjectFile.HasExtension(path))
        {
            var before = ProjectSettings.From(Settings);
            PrepareChainletProject(path); // 読めなければここで例外。今のラックと設定は変わらない
            if (_engine.IsRunning && before.SameEngineSettings(ProjectSettings.From(Settings)))
            {
                _engine.RemoveAllPlugins();
                RestorePendingProject();
                ApplyRouting();
            }
            else
            {
                // ドライバや OSC の設定が違うので、プロジェクトの設定で起動し直す。
                // 起動できなかった場合、ラックは次にオーディオ設定を適用して起動できた時点で復元される
                StopEngine();
                StartEngine();
            }
        }
        else
        {
            // Carla の .carxp はラックだけ。設定は変えない
            RequireRunning();
            // Carla の読み込みは今のラックに追加するだけなので、先に空にして入れ替える
            _engine.RemoveAllPlugins();
            _visibleUis.Clear();
            _pluginsDirty = true;
            if (!_engine.LoadProject(path))
            {
                // ラックはもう空にしてあるので、前のプロジェクトのパスを残すと、保存で空のラックを上書きしてしまう
                SetProject(null);
                ClearModified();
                throw new InvalidOperationException(Strings.T("error.loadFailed", ("reason", _engine.LastError)));
            }
            // 読めなかったプラグインは Carla が黙って飛ばすので、数を比べて知らせる（ApplyRestoreOutcome）
            _lastRestore = new RestoreOutcome(false, Math.Max(0, RackXml.CountPlugins(path) - (int)_engine.PluginCount));
            ApplyRouting(); // プロジェクトが保存済みの接続を復元するので、つなぎ直す
        }
        _visibleUis.Clear();
        SetProject(path);
        ClearModified();
        AppLog.Info("プロジェクトを開いた: " + path);
        ApplyRestoreOutcome();
        _pluginsDirty = true;
        return new { engine = GetEngineState(), plugins = PluginsReply(), settings = Settings };
    }

    public List<PluginDto> NewProject()
    {
        RequireRunning();
        _engine.RemoveAllPlugins();
        _visibleUis.Clear();
        SetProject(null);
        ClearModified();
        _pluginsDirty = true;
        return PluginsReply();
    }

    private void SetProject(string? path)
    {
        ProjectPath = path;
        Settings.LastProject = path;
        SaveSettings();
        _engineDirty = true;
    }
}
