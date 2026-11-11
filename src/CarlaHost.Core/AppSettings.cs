using System.Text.Json;
using System.Text.Json.Serialization;

namespace CarlaHost.Core;

/// <summary>%APPDATA%\Chainlet\settings.json の内容（BRIDGE.md の Settings）。</summary>
public sealed class AppSettings
{
    public string Driver { get; set; } = "";
    public string Device { get; set; } = "";
    public int? SampleRate { get; set; }
    public int? BufferSize { get; set; }
    public bool OscEnabled { get; set; } = true;
    public int OscTcpPort { get; set; } = 22752;
    public int OscUdpPort { get; set; } = 22752;
    public string ClientName { get; set; } = "Carla";
    public List<string> PluginFolders { get; set; } = DefaultPluginFolders();
    public string? LastProject { get; set; }
    /// <summary>ラック入出力につなぐデバイスのチャンネル（1 始まり、0 = なし）。</summary>
    public int InputLeft { get; set; } = 1;
    public int InputRight { get; set; } = 2;
    public int OutputLeft { get; set; } = 1;
    public int OutputRight { get; set; } = 2;
    /// <summary>RME TotalMix FX の Global OSC 連携（チャンネル名取得）。</summary>
    public TotalMixSettings TotalMix { get; set; } = new();
    /// <summary>画面のテーマ。"auto"（Windows の設定に従う）/ "light" / "dark"。</summary>
    public string Theme { get; set; } = "auto";

    /// <summary>テーマの値を "auto" / "light" / "dark" のどれかに直す（それ以外は "auto"）。</summary>
    public static string NormalizeTheme(string? theme) => theme is "light" or "dark" ? theme : "auto";

    public static List<string> DefaultPluginFolders() =>
        new[]
        {
            @"C:\Program Files\Common Files\VST3",
            @"C:\Program Files\Common Files\CLAP",
            @"C:\Program Files\VSTPlugins",
            @"C:\Program Files\Steinberg\VSTPlugins",
        }.Where(Directory.Exists).ToList();
}

/// <summary>TotalMix FX Global OSC の接続設定。</summary>
public sealed class TotalMixSettings
{
    public bool Enabled { get; set; } = false;
    public string Host { get; set; } = "127.0.0.1";
    public int SendPort { get; set; } = 27004;     // TotalMix の Port incoming
    public int ReceivePort { get; set; } = 29004;  // TotalMix の Port outgoing
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string DefaultPath => Path.Combine(AppPaths.Roaming, "settings.json");

    /// <summary>読み込む。無い・壊れている場合は既定値。</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
            if (s is null) return new AppSettings();
            s.PluginFolders ??= AppSettings.DefaultPluginFolders();
            s.Driver ??= "";
            s.Device ??= "";
            s.ClientName = string.IsNullOrWhiteSpace(s.ClientName) ? "Carla" : s.ClientName;
            s.TotalMix ??= new();
            if (string.IsNullOrWhiteSpace(s.TotalMix.Host)) s.TotalMix.Host = "127.0.0.1";
            s.Theme = AppSettings.NormalizeTheme(s.Theme);
            return s;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Json));
    }
}
