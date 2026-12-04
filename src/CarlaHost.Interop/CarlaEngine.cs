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

    // パッチベイ状態（コールバックから更新されるので _patchLock で保護する）
    private readonly object _patchLock = new();
    private readonly HashSet<uint> _inputPorts = [];
    private readonly HashSet<uint> _outputPorts = [];
    private readonly Dictionary<uint, RackConnection> _connections = [];

    /// <summary>
    /// エンジンのコールバック。エンジンのスレッド（UI スレッド以外）から呼ばれることがあるため、
    /// UI 更新は購読側でディスパッチすること。
    /// </summary>
    public event EventHandler<EngineCallbackEventArgs>? Callback;

    /// <summary>コールバックの処理中に例外が出たとき（ネイティブへは伝えずに捨てる）。ログに書くために使う。</summary>
    public static event Action<Exception>? CallbackFailed;

    public CarlaEngine()
    {
        _handle = CarlaNative.carla_standalone_host_init();
        if (_handle == 0) throw new InvalidOperationException("carla_standalone_host_init returned NULL.");
        s_current = this;
        CarlaNative.carla_set_engine_callback(_handle, s_callbackPtr, 0);
        // ラックの ON/OFF はエンジン側（プロセスで1つ）が覚えている。新しいインスタンスは両方 ON から始める
        CarlaNative.carla_set_rack_active(_handle, true, true);
        CarlaNative.carla_set_rack_active(_handle, false, true);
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
        foreach (var (option, value, text) in StartOptionValues(options ?? new EngineStartOptions()))
            SetOption(option, value, text);
        ClearPatchbayState();
        bool ok = Check(CarlaNative.carla_engine_init(_handle, driverName, clientName));
        if (ok) LastError = null;
        return ok;
    }

    /// <summary>Carla の既定のバッファサイズ（CarlaEngineData.cpp の EngineOptions）。ASIO 以外で 0 を渡したときもこの値で開く。</summary>
    public const int DefaultBufferSize = 512;

    /// <summary>
    /// 起動前に渡すオプションの一覧。Carla は前回渡した値を覚えている（エンジンを作り直しても残る）ので、
    /// 「既定」のデバイスとバッファも値として渡し直す。デバイスの "" は既定のデバイス。
    /// バッファ「既定」は DefaultBufferSize。ただし DriverChoosesBuffer のときは 0（ドライバの設定値で開く）。
    /// </summary>
    public static IEnumerable<(EngineOption Option, int Value, string? Text)> StartOptionValues(EngineStartOptions options)
    {
        yield return (EngineOption.ProcessMode, (int)options.ProcessMode, null);
        yield return (EngineOption.AudioDevice, 0, options.AudioDevice ?? "");
        yield return (EngineOption.AudioBufferSize, options.BufferSize ?? (options.DriverChoosesBuffer ? 0 : DefaultBufferSize), null);
        if (options.SampleRate is { } sr) yield return (EngineOption.AudioSampleRate, sr, null);
        yield return (EngineOption.OscEnabled, options.OscEnabled ? 1 : 0, null);
        yield return (EngineOption.OscLocalOnly, options.OscLocalOnly ? 1 : 0, null);
        if (options.OscEnabled)
        {
            yield return (EngineOption.OscPortTcp, options.OscTcpPort, null);
            yield return (EngineOption.OscPortUdp, options.OscUdpPort, null);
        }
    }

    public bool Stop()
    {
        bool ok = Check(CarlaNative.carla_engine_close(_handle));
        ClearPatchbayState();
        return ok;
    }

    // ---- ラックの音声ルーティング ---------------------------------------------------

    private const uint GroupCarla = 1, GroupDeviceIn = 2, GroupDeviceOut = 3;

    /// <summary>
    /// ドライバ（ASIO）が返す外部オーディオポートのチャンネル名を、ポート 1..N の順で返す。
    /// 取得できないポートは空文字列。パッチベイ上のポート名（capture_N / playback_N）は変わらない。
    /// </summary>
    public IReadOnlyList<string> GetExternalAudioPortNames(bool isInput)
    {
        var count = isInput ? AudioInputCount : AudioOutputCount;
        var list = new List<string>(count);
        for (var i = 1; i <= count; i++)
            list.Add(Str(CarlaNative.carla_get_external_audio_port_name(_handle, isInput, (uint)i)));
        return list;
    }

    /// <summary>デバイスの音声入力ポート数。</summary>
    public int AudioInputCount { get { lock (_patchLock) return _inputPorts.Count; } }

    /// <summary>デバイスの音声出力ポート数。</summary>
    public int AudioOutputCount { get { lock (_patchLock) return _outputPorts.Count; } }

    /// <summary>現在の接続の一覧（コピー）。</summary>
    public IReadOnlyList<RackConnection> GetRackConnections()
    {
        lock (_patchLock) return [.. _connections.Values];
    }

    /// <summary>
    /// ラックの入出力 (In L/R, Out L/R) とデバイスのチャンネルをつなぎ直す。チャンネルは 1 始まりで 0 = なし。
    /// 範囲外のチャンネルは無視する。MIDI の接続は触らない。失敗時は LastError を参照。
    /// </summary>
    public bool SetRackAudioRouting(int inputLeft, int inputRight, int outputLeft, int outputRight)
    {
        bool ok = true;
        List<RackConnection> old;
        int inCount, outCount;
        lock (_patchLock)
        {
            old = [.. _connections.Values.Where(c =>
                (c.GroupA == GroupCarla && c.PortA is >= 1 and <= 4) || (c.GroupB == GroupCarla && c.PortB is >= 1 and <= 4))];
            inCount = _inputPorts.Count;
            outCount = _outputPorts.Count;
        }
        foreach (var c in old)
            ok &= Check(CarlaNative.carla_patchbay_disconnect(_handle, true, c.Id));

        void In(int ch, uint carlaPort)
        {
            if (ch >= 1 && ch <= inCount)
                ok &= Check(CarlaNative.carla_patchbay_connect(_handle, true, GroupDeviceIn, (uint)ch, GroupCarla, carlaPort));
        }
        void Out(int ch, uint carlaPort)
        {
            if (ch >= 1 && ch <= outCount)
                ok &= Check(CarlaNative.carla_patchbay_connect(_handle, true, GroupCarla, carlaPort, GroupDeviceOut, (uint)ch));
        }
        In(inputLeft, 1);
        In(inputRight, 2);
        Out(outputLeft, 3);
        Out(outputRight, 4);
        return ok;
    }

    private bool Check(bool ok)
    {
        if (!ok) LastError = NullableStr(CarlaNative.carla_get_last_error(_handle)) ?? "unknown error";
        return ok;
    }

    private void ClearPatchbayState()
    {
        lock (_patchLock)
        {
            _inputPorts.Clear();
            _outputPorts.Clear();
            _connections.Clear();
        }
    }

    private void TrackPatchbay(EngineCallbackOpcode action, uint id, int v1, string? text)
    {
        lock (_patchLock)
        {
            switch (action)
            {
                case EngineCallbackOpcode.PatchbayPortAdded when v1 > 0:
                    if (id == GroupDeviceIn) _inputPorts.Add((uint)v1);
                    else if (id == GroupDeviceOut) _outputPorts.Add((uint)v1);
                    break;
                case EngineCallbackOpcode.PatchbayPortRemoved when v1 > 0:
                    if (id == GroupDeviceIn) _inputPorts.Remove((uint)v1);
                    else if (id == GroupDeviceOut) _outputPorts.Remove((uint)v1);
                    break;
                case EngineCallbackOpcode.PatchbayConnectionAdded:
                    var parts = (text ?? "").Split(':');
                    if (parts.Length == 4 && uint.TryParse(parts[0], out var ga) && uint.TryParse(parts[1], out var pa)
                        && uint.TryParse(parts[2], out var gb) && uint.TryParse(parts[3], out var pb))
                        _connections[id] = new RackConnection(id, ga, pa, gb, pb);
                    break;
                case EngineCallbackOpcode.PatchbayConnectionRemoved:
                    _connections.Remove(id);
                    break;
            }
        }
    }

    /// <summary>定期的に呼ぶこと。OSC メッセージの処理などはここで行われる。</summary>
    public void Idle() => CarlaNative.carla_engine_idle(_handle);

    // ---- プラグイン -----------------------------------------------------------------

    /// <summary>
    /// 指定プラグインの「前回の読み出し以降の最大ピーク」を取得して内部の保持値をリセットする。
    /// 値の順は [inL, inR, outL, outR]、線形 0〜1。ポーリング間の取りこぼしがない。
    /// エンジン未起動・範囲外の pluginId では dst を 0 で埋めて false を返す。
    /// </summary>
    /// <exception cref="ArgumentException">dst の長さが 4 未満。</exception>
    public unsafe bool ReadPeaks(uint pluginId, Span<float> dst)
    {
        if (dst.Length < 4) throw new ArgumentException("dst は 4 要素以上必要。", nameof(dst));
        if (!IsRunning)
        {
            dst[..4].Clear();
            return false;
        }
        fixed (float* p = dst)
            return CarlaNative.carla_read_peaks_hold(_handle, pluginId, p);
    }

    /// <summary>
    /// ラック全体（入力・出力）の「前回の読み出し以降の最大ピーク」を取得してリセットする。
    /// 値の順は [inL, inR, outL, outR]、線形 0〜1。エンジン未起動なら dst を 0 で埋めて false。
    /// </summary>
    public bool ReadRackPeaks(Span<float> dst) => ReadPeaks(0xFFFF, dst);

    /// <summary>
    /// ラックの入力（isInput = true）または出力の ON/OFF を設定する。OFF は無音（ブロック内でフェード）。
    /// 最初は両方 ON。エンジンを止めても状態は残り、次に起動したとき音が出る前から効く
    /// （出力を切ったまま起動し直しても、入力がそのまま出力へ流れない）。
    /// </summary>
    public bool SetRackActive(bool isInput, bool active) => CarlaNative.carla_set_rack_active(_handle, isInput, active);

    /// <summary>ラックの入力または出力が ON か（エンジン停止中も、覚えている状態を返す）。</summary>
    public bool GetRackActive(bool isInput) => CarlaNative.carla_get_rack_active(_handle, isInput);

    /// <summary>
    /// 現在の負荷（Load: 0〜100 %）と、起動後（または ClearXruns 後）の音切れ回数（Xruns）。エンジン停止中は (0, 0)。
    /// </summary>
    public (float Load, uint Xruns) GetRuntimeInfo()
    {
        if (!IsRunning) return (0f, 0u);
        nint p = CarlaNative.carla_get_runtime_engine_info(_handle);
        if (p == 0) return (0f, 0u);
        float load = BitConverter.Int32BitsToSingle(Marshal.ReadInt32(p, 0));
        uint xruns = unchecked((uint)Marshal.ReadInt32(p, 4));
        return (load, xruns);
    }

    /// <summary>音切れ回数を 0 に戻す。</summary>
    public void ClearXruns()
    {
        if (IsRunning) CarlaNative.carla_clear_engine_xruns(_handle);
    }

    /// <summary>
    /// エンジンの標準出力・標準エラー出力を、指定ファイルへ追記（バッファなし）で向ける。
    /// エンジンと同じ C ランタイムを使うモジュールに効く。
    /// パスが空、またはファイルを開けなければ false（そのとき出力先は変わらない）。
    /// </summary>
    public static bool SetLogFile(string path)
        => !string.IsNullOrEmpty(path) && CarlaNative.carla_set_log_file(path);

    public uint PluginCount => CarlaNative.carla_get_current_plugin_count(_handle);

    public bool AddInternalPlugin(string label)
        => AddPlugin(PluginType.Internal, "", null, label);

    public bool AddPlugin(PluginType type, string filename, string? name = null, string? label = null, long uniqueId = 0)
    {
        return Check(CarlaNative.carla_add_plugin(_handle, (int)BinaryType.Native, (int)type,
            filename, name, label, uniqueId, 0, PluginOptions.Null));
    }

    public bool RemovePlugin(uint pluginId) => Check(CarlaNative.carla_remove_plugin(_handle, pluginId));

    public bool RemoveAllPlugins() => Check(CarlaNative.carla_remove_all_plugins(_handle));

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
        return Check(CarlaNative.carla_switch_plugins(_handle, pluginIdA, pluginIdB));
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
        return Check(CarlaNative.carla_save_project(_handle, filename));
    }

    public bool LoadProject(string filename)
    {
        return Check(CarlaNative.carla_load_project(_handle, filename));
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
            string? text = NullableStr(valueStr);
            bool fromOsc = CarlaNative.carla_is_handling_osc(engine._handle);
            engine.TrackPatchbay((EngineCallbackOpcode)action, pluginId, v1, text);
            engine.Callback?.Invoke(engine, new EngineCallbackEventArgs(
                (EngineCallbackOpcode)action, pluginId, v1, v2, v3, valuef, text, fromOsc));
        }
        catch (Exception ex)
        {
            // ネイティブへ例外を伝播させない。知らせる先の例外も捨てる
            try { CallbackFailed?.Invoke(ex); } catch { }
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
