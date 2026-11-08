using System.Runtime.InteropServices;
using CarlaHost.Interop.Native;

namespace CarlaHost.Interop;

/// <summary>
/// Carla エンジンのラッパー。ネイティブ側はプロセス内シングルトンなので、同時に有効な
/// CarlaEngine インスタンスは 1 つだけにすること。
/// </summary>
public sealed class CarlaEngine : IDisposable
{
    // GC されないよう静的に保持する
    private static readonly EngineCallbackNative s_callback = OnNativeCallback;
    private static readonly nint s_callbackPtr = Marshal.GetFunctionPointerForDelegate(s_callback);
    private static CarlaEngine? s_current;

    private readonly nint _handle;
    private bool _disposed;

    /// <summary>
    /// エンジンのコールバック。エンジンのスレッド（UI スレッド以外）から呼ばれることがあるため、
    /// UI 更新は購読側でディスパッチすること。
    /// </summary>
    public event EventHandler<EngineCallbackEventArgs>? Callback;

    public CarlaEngine()
    {
        _handle = CarlaNative.carla_standalone_host_init();
        if (_handle == 0) throw new InvalidOperationException("carla_standalone_host_init が NULL を返した。");
        s_current = this;
        CarlaNative.carla_set_engine_callback(_handle, s_callbackPtr, 0);
    }

    // ---- ドライバ列挙 ---------------------------------------------------------------

    public static IReadOnlyList<string> GetDriverNames()
    {
        uint count = CarlaNative.carla_get_engine_driver_count();
        var list = new List<string>((int)count);
        for (uint i = 0; i < count; i++)
            list.Add(Str(CarlaNative.carla_get_engine_driver_name(i)));
        return list;
    }

    public static IReadOnlyList<string> GetDriverDeviceNames(uint driverIndex)
    {
        nint arr = CarlaNative.carla_get_engine_driver_device_names(driverIndex);
        var list = new List<string>();
        if (arr == 0) return list;
        for (int i = 0; ; i++)
        {
            nint p = Marshal.ReadIntPtr(arr, i * nint.Size);
            if (p == 0) break;
            list.Add(Str(p));
        }
        return list;
    }

    public static DriverDeviceInfo? GetDriverDeviceInfo(uint driverIndex, string deviceName)
    {
        nint p = CarlaNative.carla_get_engine_driver_device_info(driverIndex, deviceName);
        if (p == 0) return null;
        var n = Marshal.PtrToStructure<NativeDriverDeviceInfo>(p);
        var sizes = new List<uint>();
        if (n.BufferSizes != 0)
            for (int i = 0; ; i++)
            {
                int v = Marshal.ReadInt32(n.BufferSizes, i * sizeof(uint));
                if (v == 0) break;
                sizes.Add((uint)v);
            }
        var rates = new List<double>();
        if (n.SampleRates != 0)
            for (int i = 0; ; i++)
            {
                double v = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(n.SampleRates, i * sizeof(double)));
                if (v == 0.0) break;
                rates.Add(v);
            }
        return new DriverDeviceInfo((DriverDeviceHints)n.Hints, [.. sizes], [.. rates]);
    }

    // ---- エンジン制御 ---------------------------------------------------------------

    public bool IsRunning => CarlaNative.carla_is_engine_running(_handle);

    public string? LastError { get; private set; }

    public uint BufferSize => CarlaNative.carla_get_buffer_size(_handle);

    public double SampleRate => CarlaNative.carla_get_sample_rate(_handle);

    public string? OscUrlUdp => NullableStr(CarlaNative.carla_get_host_osc_url_udp(_handle));

    public string? OscUrlTcp => NullableStr(CarlaNative.carla_get_host_osc_url_tcp(_handle));

    public void SetOption(EngineOption option, int value, string? valueStr = null)
        => CarlaNative.carla_set_engine_option(_handle, (int)option, value, valueStr);

    /// <summary>オプションを（init 前に）設定してからエンジンを起動する。失敗時は LastError を参照。</summary>
    public bool Start(string driverName, string clientName, EngineStartOptions? options = null)
    {
        options ??= new EngineStartOptions();
        SetOption(EngineOption.ProcessMode, (int)options.ProcessMode);
        if (options.AudioDevice is { } dev) SetOption(EngineOption.AudioDevice, 0, dev);
        if (options.BufferSize is { } bs) SetOption(EngineOption.AudioBufferSize, bs);
        if (options.SampleRate is { } sr) SetOption(EngineOption.AudioSampleRate, sr);
        SetOption(EngineOption.OscEnabled, options.OscEnabled ? 1 : 0);
        if (options.OscEnabled)
        {
            SetOption(EngineOption.OscPortTcp, options.OscTcpPort);
            SetOption(EngineOption.OscPortUdp, options.OscUdpPort);
        }
        bool ok = CarlaNative.carla_engine_init(_handle, driverName, clientName);
        LastError = ok ? null : NullableStr(CarlaNative.carla_get_last_error(_handle)) ?? "不明なエラー";
        return ok;
    }

    public bool Stop()
    {
        bool ok = CarlaNative.carla_engine_close(_handle);
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle));
        return ok;
    }

    /// <summary>定期的に呼ぶこと。OSC メッセージの処理などはここで行われる。</summary>
    public void Idle() => CarlaNative.carla_engine_idle(_handle);

    // ---- プラグイン -----------------------------------------------------------------

    public uint PluginCount => CarlaNative.carla_get_current_plugin_count(_handle);

    public bool AddInternalPlugin(string label)
        => AddPlugin(PluginType.Internal, "", null, label);

    public bool AddPlugin(PluginType type, string filename, string? name = null, string? label = null, long uniqueId = 0)
    {
        bool ok = CarlaNative.carla_add_plugin(_handle, (int)BinaryType.Native, (int)type,
            filename, name, label, uniqueId, 0, PluginOptions.Null);
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle));
        return ok;
    }

    public bool RemovePlugin(uint pluginId) => CarlaNative.carla_remove_plugin(_handle, pluginId);

    public bool RemoveAllPlugins() => CarlaNative.carla_remove_all_plugins(_handle);

    public PluginInfo? GetPluginInfo(uint pluginId)
    {
        nint p = CarlaNative.carla_get_plugin_info(_handle, pluginId);
        if (p == 0) return null;
        var n = Marshal.PtrToStructure<NativePluginInfo>(p); // 静的バッファなので即コピー
        return new PluginInfo((PluginType)n.Type, (PluginCategory)n.Category, (PluginHints)n.Hints,
            n.OptionsAvailable, n.OptionsEnabled, Str(n.Filename), Str(n.Name), Str(n.Label),
            Str(n.Maker), Str(n.Copyright), Str(n.IconName), n.UniqueId);
    }

    public uint GetParameterCount(uint pluginId) => CarlaNative.carla_get_parameter_count(_handle, pluginId);

    public ParameterInfo? GetParameterInfo(uint pluginId, uint parameterId)
    {
        nint pi = CarlaNative.carla_get_parameter_info(_handle, pluginId, parameterId);
        if (pi == 0) return null;
        var info = Marshal.PtrToStructure<NativeParameterInfo>(pi);
        string name = Str(info.Name), symbol = Str(info.Symbol), unit = Str(info.Unit),
               comment = Str(info.Comment), group = Str(info.GroupName);
        uint scalePoints = info.ScalePointCount;

        nint pd = CarlaNative.carla_get_parameter_data(_handle, pluginId, parameterId);
        if (pd == 0) return null;
        var data = Marshal.PtrToStructure<NativeParameterData>(pd);

        nint pr = CarlaNative.carla_get_parameter_ranges(_handle, pluginId, parameterId);
        if (pr == 0) return null;
        var rng = Marshal.PtrToStructure<NativeParameterRanges>(pr);

        return new ParameterInfo(name, symbol, unit, comment, group, scalePoints,
            (ParameterType)data.Type, (ParameterHints)data.Hints, data.Index, data.Rindex,
            rng.Def, rng.Min, rng.Max, rng.Step, rng.StepSmall, rng.StepLarge);
    }

    public string GetParameterText(uint pluginId, uint parameterId)
        => Str(CarlaNative.carla_get_parameter_text(_handle, pluginId, parameterId));

    public float GetParameterValue(uint pluginId, uint parameterId)
        => CarlaNative.carla_get_current_parameter_value(_handle, pluginId, parameterId);

    /// <summary>内部パラメータ (PARAMETER_ACTIVE=-2, DRYWET=-3, VOLUME=-4 など) の現在値。</summary>
    public float GetInternalParameterValue(uint pluginId, int parameterId)
        => CarlaNative.carla_get_internal_parameter_value(_handle, pluginId, parameterId);

    public float GetDefaultParameterValue(uint pluginId, uint parameterId)
        => CarlaNative.carla_get_default_parameter_value(_handle, pluginId, parameterId);

    /// <summary>2 つのプラグインの位置を入れ替える（ContinuousRack / Patchbay 用）。</summary>
    public bool SwitchPlugins(uint pluginIdA, uint pluginIdB)
    {
        bool ok = CarlaNative.carla_switch_plugins(_handle, pluginIdA, pluginIdB);
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle));
        return ok;
    }

    /// <summary>Stop() の前に呼ぶ。</summary>
    public bool SetAboutToClose() => CarlaNative.carla_set_engine_about_to_close(_handle);

    public void SetParameterValue(uint pluginId, uint parameterId, float value)
        => CarlaNative.carla_set_parameter_value(_handle, pluginId, parameterId, value);

    public void SetActive(uint pluginId, bool active) => CarlaNative.carla_set_active(_handle, pluginId, active);

    public void SetVolume(uint pluginId, float value) => CarlaNative.carla_set_volume(_handle, pluginId, value);

    public void SetDryWet(uint pluginId, float value) => CarlaNative.carla_set_drywet(_handle, pluginId, value);

    public void ShowCustomUi(uint pluginId, bool show) => CarlaNative.carla_show_custom_ui(_handle, pluginId, show);

    // ---- プロジェクト ---------------------------------------------------------------

    public bool SaveProject(string filename)
    {
        bool ok = CarlaNative.carla_save_project(_handle, filename);
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle));
        return ok;
    }

    public bool LoadProject(string filename)
    {
        bool ok = CarlaNative.carla_load_project(_handle, filename);
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle));
        return ok;
    }

    // ---- 内部 -----------------------------------------------------------------------

    private static string Str(nint p) => p == 0 ? "" : Marshal.PtrToStringUTF8(p) ?? "";

    private static string? NullableStr(nint p) => p == 0 ? null : Marshal.PtrToStringUTF8(p);

    private static void OnNativeCallback(nint ptr, int action, uint pluginId, int v1, int v2, int v3, float valuef, nint valueStr)
    {
        var engine = s_current;
        if (engine is null) return;
        try
        {
            engine.Callback?.Invoke(engine, new EngineCallbackEventArgs(
                (EngineCallbackOpcode)action, pluginId, v1, v2, v3, valuef, NullableStr(valueStr)));
        }
        catch
        {
            // ネイティブへ例外を伝播させない
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (CarlaNative.carla_is_engine_running(_handle))
            CarlaNative.carla_engine_close(_handle);
        if (ReferenceEquals(s_current, this)) s_current = null;
    }
}
