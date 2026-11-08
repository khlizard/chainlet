using System.IO;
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

    public void Start()
    {
        StartEngine();
        _timer.Start();
        if (_engine.IsRunning && !string.IsNullOrEmpty(Settings.LastProject) && File.Exists(Settings.LastProject))
        {
            if (_engine.LoadProject(Settings.LastProject)) ProjectPath = Settings.LastProject;
            else Raise("error", new { message = "プロジェクトを開けませんでした: " + _engine.LastError });
            _pluginsDirty = true;
        }
        _engineDirty = true;
    }

    private bool StartEngine()
    {
        string driver = Settings.Driver;
        var drivers = CarlaEngine.GetDriverNames();
        if (string.IsNullOrEmpty(driver))
            driver = drivers.Contains("WASAPI") ? "WASAPI" : drivers.FirstOrDefault() ?? "";
        _currentDriver = driver;

        var opts = new EngineStartOptions
        {
            ProcessMode = EngineProcessMode.ContinuousRack,
            OscEnabled = Settings.OscEnabled,
            OscTcpPort = Settings.OscTcpPort,
            OscUdpPort = Settings.OscUdpPort,
            AudioDevice = string.IsNullOrEmpty(Settings.Device) ? null : Settings.Device,
            BufferSize = Settings.BufferSize,
            SampleRate = Settings.SampleRate,
        };
        string clientName = string.IsNullOrWhiteSpace(Settings.ClientName) ? "Carla" : Settings.ClientName;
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
        if (ok) RestorePendingProject();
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
        Flush();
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

    private void ShiftVisibleAfterRemove(uint removed)
    {
        var shifted = _visibleUis.Where(i => i != removed).Select(i => i > removed ? i - 1 : i).ToList();
        _visibleUis.Clear();
        foreach (var i in shifted) _visibleUis.Add(i);
    }

    private void Raise(string name, object? data) => EventRaised?.Invoke(name, data);

    // ---- 状態の組み立て -------------------------------------------------------------

    public EngineStateDto GetEngineState()
    {
        bool running = _engine.IsRunning;
        return new EngineStateDto(
            running, _currentDriver.Length > 0 ? _currentDriver : Settings.Driver, Settings.Device,
            running ? _engine.SampleRate : 0, running ? (int)_engine.BufferSize : 0, Settings.ClientName,
            new OscDto(Settings.OscEnabled, Settings.OscTcpPort, Settings.OscUdpPort,
                running ? _engine.OscUrlTcp : null, running ? _engine.OscUrlUdp : null),
            ProjectPath, LastError);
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

    public object GetState() => new { engine = GetEngineState(), settings = Settings, plugins = GetPlugins() };

    public List<DriverDto> ListDrivers()
    {
        var names = CarlaEngine.GetDriverNames();
        var list = new List<DriverDto>();
        for (int i = 0; i < names.Count; i++)
            list.Add(new DriverDto(i, names[i], [.. CarlaEngine.GetDriverDeviceNames((uint)i)]));
        return list;
    }

    public DeviceInfoDto? GetDeviceInfo(int driverIndex, string device)
    {
        var info = CarlaEngine.GetDriverDeviceInfo((uint)driverIndex, device);
        return info is null ? null : new DeviceInfoDto([.. info.BufferSizes], [.. info.SampleRates]);
    }

    public EngineStateDto ApplyAudioSettings(AppSettings s)
    {
        Settings.Driver = s.Driver;
        Settings.Device = s.Device;
        Settings.SampleRate = s.SampleRate;
        Settings.BufferSize = s.BufferSize;
        Settings.OscEnabled = s.OscEnabled;
        Settings.OscTcpPort = s.OscTcpPort;
        Settings.OscUdpPort = s.OscUdpPort;
        Settings.ClientName = string.IsNullOrWhiteSpace(s.ClientName) ? "Carla" : s.ClientName;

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
        return await Task.Run(() => PluginFileScanner.Scan(folders));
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

    public List<PluginDto> AddPlugin(string path, string type)
    {
        RequireRunning();
        PluginType t = type.ToUpperInvariant() switch
        {
            "VST2" => PluginType.Vst2,
            "VST3" => PluginType.Vst3,
            "CLAP" => PluginType.Clap,
            _ => throw new ArgumentException("未対応のプラグイン種別: " + type),
        };
        if (!_engine.AddPlugin(t, path))
            throw new InvalidOperationException(_engine.LastError ?? "プラグインを追加できませんでした。");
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
        return AddPlugin(dlg.FileName, type);
    }

    public List<PluginDto> RemovePlugin(int pluginId)
    {
        CheckPlugin(pluginId);
        if (!_engine.RemovePlugin((uint)pluginId)) throw new InvalidOperationException("プラグインを削除できませんでした。");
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
        }
        _pluginsDirty = true;
        return GetPlugins();
    }

    public string SetParameter(int pluginId, int paramId, float value)
    {
        CheckPlugin(pluginId);
        if (paramId < 0 || paramId >= _engine.GetParameterCount((uint)pluginId)) throw new ArgumentException("存在しないパラメータ ID: " + paramId);
        _engine.SetParameterValue((uint)pluginId, (uint)paramId, value);
        return ParamText((uint)pluginId, (uint)paramId, value);
    }

    public void SetActive(int pluginId, bool active) { CheckPlugin(pluginId); _engine.SetActive((uint)pluginId, active); }

    public void SetVolume(int pluginId, float value) { CheckPlugin(pluginId); _engine.SetVolume((uint)pluginId, value); }

    public void SetDryWet(int pluginId, float value) { CheckPlugin(pluginId); _engine.SetDryWet((uint)pluginId, value); }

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
        if (saveAs || string.IsNullOrEmpty(path))
        {
            var dlg = new SaveFileDialog
            {
                Title = "プロジェクトを保存",
                Filter = "Carla プロジェクト (*.carxp)|*.carxp",
                DefaultExt = ".carxp",
                AddExtension = true,
                FileName = string.IsNullOrEmpty(path) ? "project.carxp" : Path.GetFileName(path),
            };
            if (dlg.ShowDialog() != true) return null;
            path = dlg.FileName;
        }
        if (!_engine.SaveProject(path)) throw new InvalidOperationException("保存に失敗しました: " + _engine.LastError);
        SetProject(path);
        return path;
    }

    public object? OpenProject()
    {
        RequireRunning();
        var dlg = new OpenFileDialog { Title = "プロジェクトを開く", Filter = "Carla プロジェクト (*.carxp)|*.carxp" };
        if (dlg.ShowDialog() != true) return null;
        if (!_engine.LoadProject(dlg.FileName)) throw new InvalidOperationException("読み込みに失敗しました: " + _engine.LastError);
        SetProject(dlg.FileName);
        _pluginsDirty = true;
        return new { engine = GetEngineState(), plugins = GetPlugins() };
    }

    public List<PluginDto> NewProject()
    {
        RequireRunning();
        _engine.RemoveAllPlugins();
        _visibleUis.Clear();
        SetProject(null);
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
