using System.Text.Json;

namespace CarlaHost.Core;

/// <summary>プロジェクトに入れる設定（音と OSC）。テーマやプラグインフォルダは PC ごとの好みなので入れない。</summary>
public sealed record ProjectSettings
{
    public string Driver { get; init; } = "";
    public string Device { get; init; } = "";
    public int? SampleRate { get; init; }
    public int? BufferSize { get; init; }
    public int InputLeft { get; init; } = 1;
    public int InputRight { get; init; } = 2;
    public int OutputLeft { get; init; } = 1;
    public int OutputRight { get; init; } = 2;
    public bool OscEnabled { get; init; } = true;
    public int OscTcpPort { get; init; } = 22752;
    public int OscUdpPort { get; init; } = 22752;
    public string ClientName { get; init; } = "Chainlet";

    public static ProjectSettings From(AppSettings s) => new()
    {
        Driver = s.Driver,
        Device = s.Device,
        SampleRate = s.SampleRate,
        BufferSize = s.BufferSize,
        InputLeft = s.InputLeft,
        InputRight = s.InputRight,
        OutputLeft = s.OutputLeft,
        OutputRight = s.OutputRight,
        OscEnabled = s.OscEnabled,
        OscTcpPort = s.OscTcpPort,
        OscUdpPort = s.OscUdpPort,
        ClientName = s.ClientName,
    };

    /// <summary>この設定を s に写す。テーマ、プラグインフォルダ、前回のプロジェクトには触らない。</summary>
    public void ApplyTo(AppSettings s)
    {
        s.Driver = Driver ?? "";
        s.Device = Device ?? "";
        s.SampleRate = SampleRate;
        s.BufferSize = BufferSize;
        s.InputLeft = InputLeft;
        s.InputRight = InputRight;
        s.OutputLeft = OutputLeft;
        s.OutputRight = OutputRight;
        s.OscEnabled = OscEnabled;
        s.OscTcpPort = OscTcpPort;
        s.OscUdpPort = OscUdpPort;
        s.ClientName = ClientName;
        s.Normalize(); // 他の PC や古い版のプロジェクトの値も、使える範囲に直す
    }

    /// <summary>null を空文字・既定値に直したもの（読み込んだ直後に使う。null と "" の違いで、起動し直さなくてよいのに起動し直さないように）。</summary>
    public ProjectSettings Normalized() => this with
    {
        Driver = Driver ?? "",
        Device = Device ?? "",
        ClientName = AppSettings.IsValidClientName(ClientName?.Trim()) ? ClientName!.Trim() : AppSettings.DefaultClientName,
    };

    /// <summary>エンジンの起動に使う項目（入出力チャンネル以外）が同じか。同じなら起動し直さずに切り替えられる。</summary>
    public bool SameEngineSettings(ProjectSettings other) =>
        this with { InputLeft = 0, InputRight = 0, OutputLeft = 0, OutputRight = 0 }
        == other with { InputLeft = 0, InputRight = 0, OutputLeft = 0, OutputRight = 0 };
}

/// <summary>
/// Chainlet のプロジェクト（.chainlet）。JSON で、設定と、Carla のプロジェクト（carxp の XML）をそのまま文字列で持つ。
/// </summary>
public sealed class ProjectFile
{
    public const string Extension = ".chainlet";
    public const string FormatName = "chainlet-project";
    public const int CurrentVersion = 1;

    public string Format { get; set; } = FormatName;
    public int Version { get; set; } = CurrentVersion;
    public ProjectSettings Settings { get; set; } = new();
    /// <summary>ラック（Carla の carxp の中身）。</summary>
    public string Rack { get; set; } = "";

    public static bool HasExtension(string? path) =>
        path is not null && path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>読み込む。Chainlet のプロジェクトとして読めない場合は InvalidDataException。</summary>
    public static ProjectFile Load(string path)
    {
        ProjectFile? f;
        try
        {
            f = JsonSerializer.Deserialize<ProjectFile>(File.ReadAllText(path), SettingsStore.Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Strings.T("project.unreadable", ("reason", ex.Message)), ex);
        }
        if (f is null || f.Format != FormatName)
            throw new InvalidDataException(Strings.T("project.notChainlet"));
        if (f.Version > CurrentVersion)
            throw new InvalidDataException(Strings.T("project.newerVersion", ("version", f.Version)));
        if (string.IsNullOrWhiteSpace(f.Rack))
            throw new InvalidDataException(Strings.T("project.noRack"));
        f.Settings = (f.Settings ?? new()).Normalized();
        return f;
    }

    /// <summary>一時ファイルに書いてから置き換える（途中で落ちても、元のプロジェクトは壊れない）。</summary>
    public static void Save(string path, ProjectFile file) =>
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(file, SettingsStore.Json));
}
