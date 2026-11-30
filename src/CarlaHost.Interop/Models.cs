namespace CarlaHost.Interop;

public sealed record PluginInfo(
    PluginType Type,
    PluginCategory Category,
    PluginHints Hints,
    uint OptionsAvailable,
    uint OptionsEnabled,
    string Filename,
    string Name,
    string Label,
    string Maker,
    string Copyright,
    string IconName,
    long UniqueId);

public sealed record ParameterInfo(
    string Name,
    string Symbol,
    string Unit,
    string Comment,
    string GroupName,
    uint ScalePointCount,
    // ParameterData
    ParameterType Type,
    ParameterHints Hints,
    int Index,
    int Rindex,
    // ParameterRanges
    float Default,
    float Min,
    float Max,
    float Step,
    float StepSmall,
    float StepLarge);

public sealed record DriverDeviceInfo(
    DriverDeviceHints Hints,
    uint[] BufferSizes,
    double[] SampleRates);

/// <summary>Start() 用のオプション。null の項目は設定しない。</summary>
public sealed record EngineStartOptions
{
    public EngineProcessMode ProcessMode { get; init; } = EngineProcessMode.ContinuousRack;
    public bool OscEnabled { get; init; }
    /// <summary>0 = ランダム、負 = 無効、1024 以上 = その番号から試行。</summary>
    public int OscTcpPort { get; init; }
    /// <summary>0 = ランダム、負 = 無効、1024 以上 = その番号から試行。</summary>
    public int OscUdpPort { get; init; }
    /// <summary>この PC からの OSC だけを受け付ける（他の機器からのメッセージは無視する）。</summary>
    public bool OscLocalOnly { get; init; }
    public string? AudioDevice { get; init; }
    public int? BufferSize { get; init; }
    /// <summary>バッファ「既定」（BufferSize が null）のとき、ドライバの設定値で開く（ASIO だけ）。</summary>
    public bool DriverChoosesBuffer { get; init; }
    public int? SampleRate { get; init; }
}

/// <summary>エンジンコールバックの内容。エンジンのスレッドから発火することがある。</summary>
public sealed class EngineCallbackEventArgs(EngineCallbackOpcode action, uint pluginId, int value1, int value2, int value3, float valueFloat, string? valueString, bool fromOsc) : EventArgs
{
    public EngineCallbackOpcode Action { get; } = action;
    public uint PluginId { get; } = pluginId;
    public int Value1 { get; } = value1;
    public int Value2 { get; } = value2;
    public int Value3 { get; } = value3;
    public float ValueFloat { get; } = valueFloat;
    public string? ValueString { get; } = valueString;
    /// <summary>この通知が、受信した OSC メッセージの処理中に発生したものか。</summary>
    public bool FromOsc { get; } = fromOsc;
}

/// <summary>パッチベイ接続 1 本（グループ A のポート A → グループ B のポート B）。</summary>
public sealed record RackConnection(uint Id, uint GroupA, uint PortA, uint GroupB, uint PortB);
