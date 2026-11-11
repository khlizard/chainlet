namespace CarlaHost.App;

// BRIDGE.md の型。System.Text.Json の camelCase で送出する。

public sealed record OscDto(bool Enabled, int TcpPort, int UdpPort, string? UrlTcp, string? UrlUdp);

public sealed record EngineStateDto(
    bool Running, string Driver, string Device, double SampleRate, int BufferSize, string ClientName,
    OscDto Osc, string? ProjectPath, string? LastError, int InputChannels, int OutputChannels, bool Starting,
    IReadOnlyList<string> InputChannelNames, IReadOnlyList<string> OutputChannelNames);

/// <summary>
/// TotalMix FX との連携状態とチャンネル名。Status は "off"（無効）/ "waiting"（応答待ち）/ "connected" / "error"。
/// Inputs / Playbacks はチャンネル 1.. の順（0 始まりの配列）。ASIO の入力は Input、出力は Playback に当たる。
/// </summary>
public sealed record InterfaceInfoDto(
    bool Enabled, string Host, int SendPort, int ReceivePort, string Status, string? Error, string? Device,
    IReadOnlyList<string> Inputs, IReadOnlyList<string> Playbacks);

public sealed record ParameterDto(
    int Id, string Name, string Unit, string Text, double Value, double Min, double Max, double Def, double Step,
    bool IsBoolean, bool IsInteger, bool IsAutomatable);

public sealed record PluginDto(
    int Id, string Name, string Label, string Maker, string Type, string Filename,
    bool HasCustomUi, bool UiVisible, bool Active, double Volume, double DryWet, List<ParameterDto> Parameters);

public sealed record DriverDto(int Index, string Name, List<string> Devices);

public sealed record DeviceInfoDto(List<uint> BufferSizes, List<double> SampleRates);
