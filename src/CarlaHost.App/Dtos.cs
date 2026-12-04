using CarlaHost.Core;

namespace CarlaHost.App;

// BRIDGE.md の型。System.Text.Json の camelCase で送出する。

public sealed record OscDto(bool Enabled, int TcpPort, int UdpPort, string? UrlTcp, string? UrlUdp);

public sealed record EngineStateDto(
    bool Running, string Driver, string Device, double SampleRate, int BufferSize, string ClientName,
    OscDto Osc, string? ProjectPath, string? LastError, int InputChannels, int OutputChannels, bool Starting,
    IReadOnlyList<string> InputChannelNames, IReadOnlyList<string> OutputChannelNames,
    bool Modified, bool InputActive, bool OutputActive);

public sealed record ParameterDto(
    int Id, string Name, string Unit, string Text, double Value, double Min, double Max, double Def, double Step,
    bool IsBoolean, bool IsInteger, bool IsAutomatable);

public sealed record PluginDto(
    int Id, string Name, string Label, string Maker, string Type, string Filename,
    bool HasCustomUi, bool UiVisible, bool Active, double Volume, double DryWet, List<ParameterDto> Parameters);

/// <summary>setLanguage の応答。Language は決まった言語（設定が "auto" でも "ja" / "en"）。</summary>
public sealed record LanguageDto(AppSettings Settings, string Language);

public sealed record DriverDto(int Index, string Name, List<string> Devices);

public sealed record DeviceInfoDto(List<uint> BufferSizes, List<double> SampleRates);
