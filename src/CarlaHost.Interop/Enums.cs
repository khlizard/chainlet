namespace CarlaHost.Interop;

/// <summary>BinaryType (CarlaBackend.h)。</summary>
public enum BinaryType
{
    None = 0,
    Posix32 = 1,
    Posix64 = 2,
    Win32 = 3,
    Win64 = 4,
    Other = 5,
    /// <summary>Windows x64 ネイティブ。</summary>
    Native = Win64,
}

/// <summary>PluginType (CarlaBackend.h)。</summary>
public enum PluginType
{
    None = 0,
    Internal = 1,
    Ladspa = 2,
    Dssi = 3,
    Lv2 = 4,
    Vst2 = 5,
    Vst3 = 6,
    Au = 7,
    Dls = 8,
    Gig = 9,
    Sf2 = 10,
    Sfz = 11,
    Jack = 12,
    Jsfx = 13,
    Clap = 14,
}

/// <summary>PluginCategory (CarlaBackend.h)。</summary>
public enum PluginCategory
{
    None = 0,
    Synth = 1,
    Delay = 2,
    Eq = 3,
    Filter = 4,
    Distortion = 5,
    Dynamics = 6,
    Modulator = 7,
    Utility = 8,
    Other = 9,
}

/// <summary>ParameterType (CarlaBackend.h)。</summary>
public enum ParameterType
{
    Unknown = 0,
    Input = 1,
    Output = 2,
}

/// <summary>EngineOption (CarlaBackend.h、Windows ビルドで有効な値)。</summary>
public enum EngineOption
{
    Debug = 0,
    ProcessMode = 1,
    TransportMode = 2,
    ForceStereo = 3,
    PreferPluginBridges = 4,
    PreferUiBridges = 5,
    UisAlwaysOnTop = 6,
    MaxParameters = 7,
    ResetXruns = 8,
    UiBridgesTimeout = 9,
    AudioBufferSize = 10,
    AudioSampleRate = 11,
    AudioTripleBuffer = 12,
    AudioDriver = 13,
    AudioDevice = 14,
    OscEnabled = 15,
    OscPortTcp = 16,
    OscPortUdp = 17,
    FilePath = 18,
    PluginPath = 19,
    PathBinaries = 20,
    PathResources = 21,
    PreventBadBehaviour = 22,
    FrontendBackgroundColor = 23,
    FrontendForegroundColor = 24,
    FrontendUiScale = 25,
    FrontendWinId = 26,
    DebugConsoleOutput = 33,
    ClientNamePrefix = 34,
    /// <summary>この PC（ループバック）からの OSC だけを受け付ける。Chainlet で足したオプション。</summary>
    OscLocalOnly = 36,
    PluginsAreStandalone = 35,
}

/// <summary>EngineProcessMode (CarlaBackend.h)。</summary>
public enum EngineProcessMode
{
    SingleClient = 0,
    MultipleClients = 1,
    ContinuousRack = 2,
    Patchbay = 3,
    Bridge = 4,
}

/// <summary>EngineTransportMode (CarlaBackend.h)。</summary>
public enum EngineTransportMode
{
    Disabled = 0,
    Internal = 1,
    Jack = 2,
    Plugin = 3,
    Bridge = 4,
}

/// <summary>EngineCallbackOpcode (CarlaBackend.h)。</summary>
public enum EngineCallbackOpcode
{
    Debug = 0,
    PluginAdded = 1,
    PluginRemoved = 2,
    PluginRenamed = 3,
    PluginUnavailable = 4,
    ParameterValueChanged = 5,
    ParameterDefaultChanged = 6,
    ParameterMappedControlIndexChanged = 7,
    ParameterMidiChannelChanged = 8,
    OptionChanged = 9,
    ProgramChanged = 10,
    MidiProgramChanged = 11,
    UiStateChanged = 12,
    NoteOn = 13,
    NoteOff = 14,
    Update = 15,
    ReloadInfo = 16,
    ReloadParameters = 17,
    ReloadPrograms = 18,
    ReloadAll = 19,
    PatchbayClientAdded = 20,
    PatchbayClientRemoved = 21,
    PatchbayClientRenamed = 22,
    PatchbayClientDataChanged = 23,
    PatchbayPortAdded = 24,
    PatchbayPortRemoved = 25,
    PatchbayPortChanged = 26,
    PatchbayConnectionAdded = 27,
    PatchbayConnectionRemoved = 28,
    EngineStarted = 29,
    EngineStopped = 30,
    ProcessModeChanged = 31,
    TransportModeChanged = 32,
    BufferSizeChanged = 33,
    SampleRateChanged = 34,
    CancelableAction = 35,
    ProjectLoadFinished = 36,
    Nsm = 37,
    Idle = 38,
    Info = 39,
    Error = 40,
    Quit = 41,
    InlineDisplayRedraw = 42,
    PatchbayPortGroupAdded = 43,
    PatchbayPortGroupRemoved = 44,
    PatchbayPortGroupChanged = 45,
    ParameterMappedRangeChanged = 46,
    PatchbayClientPositionChanged = 47,
    EmbedUiResized = 48,
    /// <summary>Chainlet で追加。プロジェクトがプラグインを読み込み始める（Value1 = プロジェクト内の番号、ValueString = 名前）。</summary>
    ProjectLoadPluginStarted = 49,
}

/// <summary>PLUGIN_* ヒント (CarlaBackend.h)。</summary>
[Flags]
public enum PluginHints : uint
{
    None = 0,
    IsBridge = 0x001,
    IsRtSafe = 0x002,
    IsSynth = 0x004,
    HasCustomUi = 0x008,
    CanDryWet = 0x010,
    CanVolume = 0x020,
    CanBalance = 0x040,
    CanPanning = 0x080,
    NeedsFixedBuffers = 0x100,
    NeedsUiMainThread = 0x200,
    UsesMultiProgs = 0x400,
    HasInlineDisplay = 0x800,
    HasCustomEmbedUi = 0x1000,
    HasCustomUiUsingFileOpen = 0x2000,
    NeedsMainThreadIdle = 0x4000,
    HasCustomResizableUi = 0x8000,
}

/// <summary>PARAMETER_* ヒント (CarlaBackend.h)。</summary>
[Flags]
public enum ParameterHints : uint
{
    None = 0,
    IsBoolean = 0x001,
    IsInteger = 0x002,
    IsLogarithmic = 0x004,
    IsEnabled = 0x010,
    IsAutomatable = 0x020,
    IsReadOnly = 0x040,
    UsesSampleRate = 0x100,
    UsesScalePoints = 0x200,
    UsesCustomText = 0x400,
    CanBeCvControlled = 0x800,
    IsNotSaved = 0x1000,
}

/// <summary>ENGINE_DRIVER_DEVICE_* ヒント (CarlaBackend.h)。</summary>
[Flags]
public enum DriverDeviceHints : uint
{
    None = 0,
    HasControlPanel = 0x1,
    CanTripleBuffer = 0x2,
    VariableBufferSize = 0x4,
    VariableSampleRate = 0x8,
}

/// <summary>PLUGIN_OPTION_* (CarlaBackend.h)。</summary>
public static class PluginOptions
{
    /// <summary>オプションを指定しない（プラグイン既定値を使う）。</summary>
    public const uint Null = 0x10000;
}
