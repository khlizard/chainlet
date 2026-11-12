using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CarlaHost.Interop.Native;

/// <summary>EngineCallbackFunc (CarlaBackend.h) のネイティブ形。</summary>
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
internal delegate void EngineCallbackNative(nint ptr, int action, uint pluginId, int value1, int value2, int value3, float valuef, nint valueStr);

[StructLayout(LayoutKind.Sequential)]
internal struct NativePluginInfo
{
    public int Type;
    public int Category;
    public uint Hints;
    public uint OptionsAvailable;
    public uint OptionsEnabled;
    public nint Filename;
    public nint Name;
    public nint Label;
    public nint Maker;
    public nint Copyright;
    public nint IconName;
    public long UniqueId;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeParameterInfo
{
    public nint Name;
    public nint Symbol;
    public nint Unit;
    public nint Comment;
    public nint GroupName;
    public uint ScalePointCount;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeParameterData
{
    public int Type;
    public uint Hints;
    public int Index;
    public int Rindex;
    public byte MidiChannel;
    public short MappedControlIndex;
    public float MappedMinimum;
    public float MappedMaximum;
    public uint MappedFlags;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeParameterRanges
{
    public float Def;
    public float Min;
    public float Max;
    public float Step;
    public float StepSmall;
    public float StepLarge;
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativeDriverDeviceInfo
{
    public uint Hints;
    public nint BufferSizes;   // const uint32_t*, 0 終端
    public nint SampleRates;   // const double*, 0.0 終端
}

/// <summary>libcarla_standalone2.dll (CarlaHost.h) の P/Invoke 宣言。文字列は UTF-8、戻りの const char*/構造体ポインタはライブラリ所有。</summary>
internal static partial class CarlaNative
{
    private const string Lib = "libcarla_standalone2";

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial uint carla_get_engine_driver_count();

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_engine_driver_name(uint index);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_engine_driver_device_names(uint index);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_engine_driver_device_info(uint index, string name);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_standalone_host_init();

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_engine_option(nint handle, int option, int value, string? valueStr);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_engine_callback(nint handle, nint func, nint ptr);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_engine_init(nint handle, string driverName, string clientName);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_engine_close(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_engine_idle(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_is_engine_running(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_last_error(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_external_audio_port_name(nint handle, [MarshalAs(UnmanagedType.U1)] bool isInput, uint portId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static unsafe partial bool carla_read_peaks_hold(nint handle, uint pluginId, float* dst);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool carla_set_rack_active(nint handle, [MarshalAs(UnmanagedType.U1)] bool isInput, [MarshalAs(UnmanagedType.U1)] bool active);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool carla_get_rack_active(nint handle, [MarshalAs(UnmanagedType.U1)] bool isInput);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool carla_is_handling_osc(nint handle);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool carla_set_log_file(string utf8Path);

    /// <summary>struct CarlaRuntimeEngineInfo { float load; uint32_t xruns; } へのポインタ（エンジン内の静的領域）。</summary>
    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_runtime_engine_info(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_clear_engine_xruns(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial uint carla_get_buffer_size(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial double carla_get_sample_rate(nint handle);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_add_plugin(nint handle, int btype, int ptype,
        string? filename, string? name, string? label, long uniqueId, nint extraPtr, uint options);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_remove_plugin(nint handle, uint pluginId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_remove_all_plugins(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial uint carla_get_current_plugin_count(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_plugin_info(nint handle, uint pluginId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial uint carla_get_parameter_count(nint handle, uint pluginId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_parameter_info(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_parameter_data(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_parameter_ranges(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_parameter_text(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial float carla_get_current_parameter_value(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_parameter_value(nint handle, uint pluginId, uint parameterId, float value);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_active(nint handle, uint pluginId, [MarshalAs(UnmanagedType.I1)] bool onOff);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_volume(nint handle, uint pluginId, float value);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_set_drywet(nint handle, uint pluginId, float value);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial void carla_show_custom_ui(nint handle, uint pluginId, [MarshalAs(UnmanagedType.I1)] bool yesNo);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_patchbay_connect(nint handle, [MarshalAs(UnmanagedType.I1)] bool external, uint groupIdA, uint portIdA, uint groupIdB, uint portIdB);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_patchbay_disconnect(nint handle, [MarshalAs(UnmanagedType.I1)] bool external, uint connectionId);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_save_project(nint handle, string filename);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_load_project(nint handle, string filename);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_host_osc_url_tcp(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial nint carla_get_host_osc_url_udp(nint handle);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial float carla_get_internal_parameter_value(nint handle, uint pluginId, int parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    internal static partial float carla_get_default_parameter_value(nint handle, uint pluginId, uint parameterId);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_switch_plugins(nint handle, uint pluginIdA, uint pluginIdB);

    [LibraryImport(Lib)]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvCdecl) })]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static partial bool carla_set_engine_about_to_close(nint handle);
}
