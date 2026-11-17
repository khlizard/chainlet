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
    private readonly DispatcherTimer _timer;
    private readonly string _settingsPath = SettingsStore.DefaultPath;

    private readonly Dictionary<(uint, uint), float> _dirtyParams = new();
    private readonly HashSet<uint> _dirtyPluginStates = new();
    private readonly HashSet<uint> _visibleUis = new();
    private bool _pluginsDirty, _engineDirty, _suppress, _disposed;
    private string? _restoreFile;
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

    public EngineService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        Settings = SettingsStore.Load(_settingsPath);
        _engine.Callback += OnEngineCallback;
        _timer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(20) };
        _timer.Tick += (_, _) => Tick();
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
                LastError = "エンジンの初期化に失敗しました: " + ex.Message;
                _timer.Start(); // 状態を画面へ送るため
            }
            finally { _startPending = false; _engineDirty = true; }
        });
    }

    public void Start()
    {
        string? last = Settings.LastProject;
        bool exists = !string.IsNullOrEmpty(last) && File.Exists(last);
        string? openError = null;
        if (exists && ProjectFile.HasExtension(last))
        {
            // 設定もプロジェクトのものにしてから起動する（ラックは起動に成功した時点で復元される）
            try
            {
                PrepareChainletProject(last!);
                ProjectPath = last;
                SaveSettings();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                openError = ex.Message;
            }
        }
        StartEngine();
        _timer.Start();
        if (openError is not null) Raise("error", new { message = "プロジェクトを開けませんでした: " + openError });
        if (_engine.IsRunning && exists && !ProjectFile.HasExtension(last))
        {
            if (_engine.LoadProject(last!)) ProjectPath = last;
            else Raise("error", new { message = "プロジェクトを開けませんでした: " + _engine.LastError });
            ApplyRouting(); // プロジェクトが保存済みの接続を復元するので、つなぎ直す
        }
        if (ProjectPath is not null) AppLog.Info("プロジェクトを開いた: " + ProjectPath);
        ClearModified();
        _pluginsDirty = true;
        _engineDirty = true;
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
        if (_restoreFile is { } old) { try { File.Delete(old); } catch { } }
        _restoreFile = tmp;
        file.Settings.ApplyTo(Settings);
    }

    private bool StartEngine()
    {
        string driver = Settings.Driver;
        var drivers = CarlaEngine.GetDriverNames();
        if (string.IsNullOrEmpty(driver))
            driver = drivers.Contains("WASAPI") ? "WASAPI" : drivers.FirstOrDefault() ?? "";
        if (driver == AsioDriver && !_engine.IsRunning) PrefetchAsio(drivers);
        _currentDriver = driver;

        var opts = new EngineStartOptions
        {
            ProcessMode = EngineProcessMode.ContinuousRack,
            OscEnabled = Settings.OscEnabled,
            OscTcpPort = Settings.OscTcpPort,
            OscUdpPort = Settings.OscUdpPort,
            OscLocalOnly = !Settings.OscAllowRemote,
            AudioDevice = string.IsNullOrEmpty(Settings.Device) ? null : Settings.Device,
            BufferSize = Settings.BufferSize,
            SampleRate = Settings.SampleRate,
        };
        string clientName = string.IsNullOrWhiteSpace(Settings.ClientName) ? "Chainlet" : Settings.ClientName;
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
            // 入力・出力の ON/OFF はエンジンを起動し直すと ON に戻るので、今の状態を入れ直す
            _engine.SetRackActive(true, _inputActive);
            _engine.SetRackActive(false, _outputActive);
            _quietUntil = Environment.TickCount64 + 2000;
            _lastRuntime = (-1, 0);
        }
        else
        {
            AppLog.Error($"エンジンを起動できません: {driver} / {Settings.Device} : {LastError}");
        }
        return ok;
    }

    private void RestorePendingProject()
    {
        if (_restoreFile is null) return;
        string f = _restoreFile;
        _restoreFile = null;
        if (File.Exists(f))
        {
            if (!_engine.LoadProject(f)) Raise("error", new { message = "プラグイン構成の復元に失敗: " + _engine.LastError });
            try { File.Delete(f); } catch { }
        }
    }

    /// <summary>設定のチャンネルをラックの入出力につなぐ。失敗しても呼び出し元は失敗させず、error イベントで知らせる。</summary>
    private void ApplyRouting()
    {
        if (!_engine.IsRunning) return;
        if (!_engine.SetRackAudioRouting(Settings.InputLeft, Settings.InputRight, Settings.OutputLeft, Settings.OutputRight))
            Raise("error", new { message = "入出力チャンネルの接続に失敗: " + _engine.LastError });
    }

    public AppSettings SetAudioRouting(int inputLeft, int inputRight, int outputLeft, int outputRight)
    {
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
        if (theme is not ("auto" or "light" or "dark")) throw new ArgumentException("テーマは auto / light / dark のどれかを指定してください");
        Settings.Theme = theme;
        SaveSettings();
        ThemeChanged?.Invoke(theme);
        return Settings;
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
        _timer.Stop();
        try { StopEngine(); } catch { }
        _engine.Dispose();
    }

    // ---- 定期処理・コールバック -----------------------------------------------------

    private void Tick()
    {
        if (_disposed) return;
        _engine.Idle();
        PollRackActive();
        Flush();
        if (!_suppress) FlushLevels();
        if (!_suppress) FlushRuntime();
    }

    // 入力・出力の ON/OFF は OSC でも変わるので、エンジンの値を見て画面に知らせる
    private void PollRackActive()
    {
        if (_suppress || !_engine.IsRunning) return;
        bool input = _engine.GetRackActive(true), output = _engine.GetRackActive(false);
        if (input == _inputActive && output == _outputActive) return;
        _inputActive = input;
        _outputActive = output;
        _engineDirty = true;
    }

    /// <summary>ラックの入力（target = "input"）または出力（"output"）を ON/OFF する。OFF は無音。</summary>
    public void SetRackActive(string target, bool active)
    {
        if (target is not ("input" or "output")) throw new ArgumentException("target は input か output を指定してください");
        RequireRunning();
        bool isInput = target == "input";
        if (!_engine.SetRackActive(isInput, active)) throw new InvalidOperationException("切り替えできませんでした。");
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
        if (_suppress) return;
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
                if (pid < _engine.PluginCount)
                    Raise("parameterChanged", new { pluginId = pid, paramId, value, text = ParamText(pid, paramId, value) });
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
        _dispatcher.BeginInvoke(() => HandleCallback(e));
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
                if (!_suppress) Raise("error", new { message = e.ValueString ?? "" });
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
        if (Modified || e.FromOsc || _suppress || Environment.TickCount64 < _quietUntil) return;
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

    private void Raise(string name, object? data)
    {
        if (name == "error") AppLog.Error("画面に出したエラー: " + JsonSerializer.Serialize(data, SettingsStore.Json).ReplaceLineEndings(" "));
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
        return new { engine = GetEngineState(), settings = Settings, plugins = GetPlugins(), app = new { version = AppVersion, sourceUrl = SourceUrl } };
    }

    public const string SourceUrl = "https://github.com/khlizard/chainlet";

    public static string AppVersion => typeof(EngineService).Assembly.GetName().Version?.ToString(3) ?? "?";

    // 同梱のライセンス文書を、既定のアプリ（メモ帳など）で開く
    public void OpenDocument(string name)
    {
        string file = name switch
        {
            "license" => "LICENSE.txt",
            "notices" => "THIRD-PARTY-NOTICES.txt",
            _ => throw new InvalidOperationException("未知の文書: " + name),
        };
        string path = Path.Combine(AppContext.BaseDirectory, file);
        if (!File.Exists(path)) throw new InvalidOperationException("ファイルが見つかりません: " + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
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
        bool asio = driverIndex >= 0 && driverIndex < names.Count && names[driverIndex] == AsioDriver;
        if (asio && AsioRunning)
            return _asioInfo.TryGetValue(device, out var cached) ? cached : null;
        var info = QueryDeviceInfo((uint)driverIndex, device);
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
        var before = ProjectSettings.From(Settings);
        Settings.Driver = s.Driver;
        Settings.Device = s.Device;
        Settings.SampleRate = s.SampleRate;
        Settings.BufferSize = s.BufferSize;
        Settings.OscEnabled = s.OscEnabled;
        Settings.OscTcpPort = s.OscTcpPort;
        Settings.OscUdpPort = s.OscUdpPort;
        Settings.OscAllowRemote = s.OscAllowRemote;
        Settings.ClientName = string.IsNullOrWhiteSpace(s.ClientName) ? "Chainlet" : s.ClientName;

        _suppress = true;
        try
        {
            if (_engine.IsRunning)
            {
                if (_engine.PluginCount > 0)
                {
                    string tmp = Path.Combine(Path.GetTempPath(), "carlahost-" + Guid.NewGuid().ToString("N") + ".carxp");
                    if (_engine.SaveProject(tmp)) _restoreFile = tmp;
                    else throw new InvalidOperationException("プラグイン構成を一時保存できませんでした: " + _engine.LastError);
                }
                StopEngine();
            }
            StartEngine();
        }
        finally
        {
            _suppress = false;
        }
        SaveSettings();
        if (before != ProjectSettings.From(Settings)) MarkModified(); // プロジェクトに入る設定が変わった
        _pluginsDirty = true;
        _engineDirty = false;
        var state = GetEngineState();
        Raise("engineState", state);
        return state;
    }

    public void SaveSettings() => SettingsStore.Save(_settingsPath, Settings);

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
                var o = JsonSerializer.Deserialize<ScanOutput>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web));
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
        var dlg = new OpenFolderDialog { Title = "プラグインフォルダを選択" };
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    private void RequireRunning()
    {
        if (!_engine.IsRunning) throw new InvalidOperationException("エンジンが停止しています。" + (LastError is null ? "" : " " + LastError));
    }

    private void CheckPlugin(int id)
    {
        RequireRunning();
        if (id < 0 || id >= _engine.PluginCount) throw new ArgumentException("存在しないプラグイン ID: " + id);
    }

    public List<PluginDto> AddPlugin(string path, string type, string? label)
    {
        RequireRunning();
        PluginType t = type.ToUpperInvariant() switch
        {
            "VST2" => PluginType.Vst2,
            "VST3" => PluginType.Vst3,
            "CLAP" => PluginType.Clap,
            _ => throw new ArgumentException("未対応のプラグイン種別: " + type),
        };
        if (!_engine.AddPlugin(t, path, null, label))
        {
            AppLog.Error($"プラグインを追加できません: {type} {path} {label} : {_engine.LastError}");
            throw new InvalidOperationException(_engine.LastError ?? "プラグインを追加できませんでした。");
        }
        MarkModified();
        _pluginsDirty = true;
        return GetPlugins();
    }

    public List<PluginDto>? AddPluginFromDialog()
    {
        var dlg = new OpenFileDialog
        {
            Title = "プラグインを選択",
            Filter = "プラグイン (*.vst3;*.clap;*.dll)|*.vst3;*.clap;*.dll|VST3 (*.vst3)|*.vst3|CLAP (*.clap)|*.clap|VST2 (*.dll)|*.dll",
        };
        if (dlg.ShowDialog() != true) return null;
        string type = Path.GetExtension(dlg.FileName).ToLowerInvariant() switch
        {
            ".vst3" => "VST3",
            ".clap" => "CLAP",
            ".dll" => "VST2",
            _ => throw new ArgumentException("未対応の拡張子です。"),
        };
        return AddPlugin(dlg.FileName, type, null);
    }

    public List<PluginDto> RemovePlugin(int pluginId)
    {
        CheckPlugin(pluginId);
        if (!_engine.RemovePlugin((uint)pluginId)) throw new InvalidOperationException("プラグインを削除できませんでした。");
        MarkModified();
        _pluginsDirty = true;
        return GetPlugins();
    }

    public List<PluginDto> MovePlugin(int pluginId, int toIndex)
    {
        CheckPlugin(pluginId);
        int last = (int)_engine.PluginCount - 1;
        toIndex = Math.Clamp(toIndex, 0, last);
        int cur = pluginId;
        while (cur != toIndex)
        {
            int next = cur < toIndex ? cur + 1 : cur - 1;
            if (!_engine.SwitchPlugins((uint)cur, (uint)next))
                throw new InvalidOperationException("並べ替えに失敗しました: " + _engine.LastError);
            // 表示中 UI の位置も入れ替える
            bool a = _visibleUis.Contains((uint)cur), b = _visibleUis.Contains((uint)next);
            _visibleUis.Remove((uint)cur); _visibleUis.Remove((uint)next);
            if (a) _visibleUis.Add((uint)next);
            if (b) _visibleUis.Add((uint)cur);
            cur = next;
            MarkModified();
        }
        _pluginsDirty = true;
        return GetPlugins();
    }

    public string SetParameter(int pluginId, int paramId, float value)
    {
        CheckPlugin(pluginId);
        if (paramId < 0 || paramId >= _engine.GetParameterCount((uint)pluginId)) throw new ArgumentException("存在しないパラメータ ID: " + paramId);
        _engine.SetParameterValue((uint)pluginId, (uint)paramId, value);
        MarkModified();
        return ParamText((uint)pluginId, (uint)paramId, value);
    }

    public void SetActive(int pluginId, bool active) { CheckPlugin(pluginId); _engine.SetActive((uint)pluginId, active); MarkModified(); }

    public void SetVolume(int pluginId, float value) { CheckPlugin(pluginId); _engine.SetVolume((uint)pluginId, value); MarkModified(); }

    public void SetDryWet(int pluginId, float value) { CheckPlugin(pluginId); _engine.SetDryWet((uint)pluginId, value); MarkModified(); }

    public void ShowPluginUi(int pluginId, bool show)
    {
        CheckPlugin(pluginId);
        var info = _engine.GetPluginInfo((uint)pluginId);
        if (info is null || !info.Hints.HasFlag(PluginHints.HasCustomUi))
            throw new InvalidOperationException("このプラグインには専用画面がありません。");
        _engine.ShowCustomUi((uint)pluginId, show);
        // ホストから開閉したときは UI_STATE_CHANGED が来ないプラグインがあるため、ここで状態を反映する
        // （ユーザーがプラグイン画面を閉じた場合はコールバックで更新される）
        if (show) _visibleUis.Add((uint)pluginId); else _visibleUis.Remove((uint)pluginId);
        _dirtyPluginStates.Add((uint)pluginId);
    }

    public string? SaveProject(bool saveAs)
    {
        RequireRunning();
        string? path = ProjectPath;
        // 保存は常に .chainlet（設定も入る）。.carxp を開いている場合は保存先を選び直す
        if (saveAs || string.IsNullOrEmpty(path) || !ProjectFile.HasExtension(path))
        {
            var dlg = new SaveFileDialog
            {
                Title = "プロジェクトを保存",
                Filter = "Chainlet プロジェクト (*.chainlet)|*.chainlet",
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
        // エンジンはファイルにしか保存できないので、一時ファイルに書かせて中身を取り込む
        string tmp = TempRackPath();
        try
        {
            if (!_engine.SaveProject(tmp)) throw new InvalidOperationException("保存に失敗しました: " + _engine.LastError);
            ProjectFile.Save(path, new ProjectFile { Settings = ProjectSettings.From(Settings), Rack = File.ReadAllText(tmp) });
        }
        finally
        {
            try { File.Delete(tmp); } catch { }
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
            Title = "プロジェクトを開く",
            Filter = "プロジェクト (*.chainlet;*.carxp)|*.chainlet;*.carxp|Chainlet プロジェクト (*.chainlet)|*.chainlet|Carla プロジェクト (*.carxp)|*.carxp",
        };
        if (dlg.ShowDialog() != true) return null;
        string path = dlg.FileName;

        if (ProjectFile.HasExtension(path))
        {
            var before = ProjectSettings.From(Settings);
            PrepareChainletProject(path); // 読めなければここで例外。今のラックと設定は変わらない
            _suppress = true;
            try
            {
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
            finally
            {
                _suppress = false;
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
            if (!_engine.LoadProject(path)) throw new InvalidOperationException("読み込みに失敗しました: " + _engine.LastError);
            ApplyRouting(); // プロジェクトが保存済みの接続を復元するので、つなぎ直す
        }
        _visibleUis.Clear();
        SetProject(path);
        ClearModified();
        AppLog.Info("プロジェクトを開いた: " + path);
        _pluginsDirty = true;
        return new { engine = GetEngineState(), plugins = GetPlugins(), settings = Settings };
    }

    public List<PluginDto> NewProject()
    {
        RequireRunning();
        _engine.RemoveAllPlugins();
        _visibleUis.Clear();
        SetProject(null);
        ClearModified();
        _pluginsDirty = true;
        return GetPlugins();
    }

    private void SetProject(string? path)
    {
        ProjectPath = path;
        Settings.LastProject = path;
        SaveSettings();
        _engineDirty = true;
    }
}
