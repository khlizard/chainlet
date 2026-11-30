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
    /// <summary>他の機器からの OSC も受け付けるか。既定はこの PC からだけ。プロジェクトには入れない。</summary>
    public bool OscAllowRemote { get; set; }
    public string ClientName { get; set; } = "Chainlet";
    public List<string> PluginFolders { get; set; } = DefaultPluginFolders();
    public string? LastProject { get; set; }
    /// <summary>ラック入出力につなぐデバイスのチャンネル（1 始まり、0 = なし）。</summary>
    public int InputLeft { get; set; } = 1;
    public int InputRight { get; set; } = 2;
    public int OutputLeft { get; set; } = 1;
    public int OutputRight { get; set; } = 2;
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

public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string DefaultPath => Path.Combine(AppPaths.Roaming, "settings.json");

    /// <summary>読み込む。無い・壊れている場合は既定値。ファイルには触らない（壊れたファイルの退避は <see cref="Open"/>）。</summary>
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            return Parse(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// アプリの設定として読み込む。
    /// <list type="bullet">
    /// <item>無い：既定値。保存してよい。</item>
    /// <item>JSON として壊れている：settings.&lt;日時&gt;.bad.json に退避して既定値。退避しないと、次の保存で利用者の設定が消える。</item>
    /// <item>読めない（ほかのプログラムが使用中、権限が無い）：既定値。中身は正しいかもしれないので、保存しない（Writable = false）。</item>
    /// </list>
    /// </summary>
    public static SettingsLoad Open(string path)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return new SettingsLoad(new AppSettings(), true, null);
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new SettingsLoad(new AppSettings(), false, null);
        }

        try
        {
            if (Parse(text) is { } s) return new SettingsLoad(s, true, null);
        }
        catch (JsonException)
        {
        }
        // 壊れている。退避できなければ、上書きで消さないよう保存しない
        string? backup = MoveAside(path);
        return new SettingsLoad(new AppSettings(), backup is not null, backup);
    }

    private static AppSettings? Parse(string text)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(text, Json);
        if (s is null) return null;
        s.PluginFolders ??= AppSettings.DefaultPluginFolders();
        s.Driver ??= "";
        s.Device ??= "";
        s.ClientName = string.IsNullOrWhiteSpace(s.ClientName) ? "Chainlet" : s.ClientName;
        s.Theme = AppSettings.NormalizeTheme(s.Theme);
        return s;
    }

    /// <summary>path を &lt;名前&gt;.&lt;日時&gt;.bad.json に移す（同名があれば -2、-3…）。移した先、できなければ null。</summary>
    private static string? MoveAside(string path)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string stem = Path.GetFileNameWithoutExtension(path) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        for (int n = 1; n < 100; n++)
        {
            string dest = Path.Combine(dir, stem + (n == 1 ? "" : "-" + n) + ".bad.json");
            if (File.Exists(dest)) continue; // Move は上書きしないが、先に確かめて番号を進める
            try
            {
                File.Move(path, dest);
                return dest;
            }
            catch (IOException) when (File.Exists(dest))
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        return null;
    }

    public static void Save(string path, AppSettings settings) =>
        AtomicFile.WriteAllText(path, JsonSerializer.Serialize(settings, Json));
}

/// <summary><see cref="SettingsStore.Open"/> の結果。BackupPath は壊れていたファイルを退避した先。</summary>
public sealed record SettingsLoad(AppSettings Settings, bool Writable, string? BackupPath);
