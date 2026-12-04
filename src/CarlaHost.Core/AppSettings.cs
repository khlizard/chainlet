using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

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
    /// <summary>画面の言語。"auto"（Windows の表示言語に従う）か、対応している言語（"ja" / "en"）。プロジェクトには入れない。</summary>
    public string Language { get; set; } = "auto";
    /// <summary>起動時に GitHub Releases で新しい版を探すか（Setup で入れたものとポータブル版だけ）。画面には項目が無く、settings.json で切り替える。</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>テーマの値を "auto" / "light" / "dark" のどれかに直す（それ以外は "auto"）。</summary>
    public static string NormalizeTheme(string? theme) => theme is "light" or "dark" ? theme : "auto";

    /// <summary>言語の値を "auto" か <see cref="Strings.Languages"/> のどれかに直す（それ以外は "auto"）。</summary>
    public static string NormalizeLanguage(string? language) =>
        language is not null && Strings.Languages.Contains(language) ? language : "auto";

    public const string DefaultClientName = "Chainlet";
    public const int DefaultOscPort = 22752;
    /// <summary>Carla が受け付ける範囲（それより小さい値は黙って無視される）。</summary>
    public const int MinSampleRate = 22050, MaxSampleRate = 384000;
    public const int MinBufferSize = 8, MaxBufferSize = 8192;

    /// <summary>既定のプラグインフォルダのうち、この PC にあるもの。Windows が C: 以外にあっても探せるよう、Program Files の場所は OS に聞く。</summary>
    public static List<string> DefaultPluginFolders()
    {
        string common = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
        string programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var list = new List<string>();
        if (common.Length > 0) list.AddRange([Path.Combine(common, "VST3"), Path.Combine(common, "CLAP")]);
        if (programs.Length > 0) list.AddRange([Path.Combine(programs, "VSTPlugins"), Path.Combine(programs, "Steinberg", "VSTPlugins")]);
        return list.Where(Directory.Exists).ToList();
    }

    /// <summary>クライアント名は OSC アドレスの先頭（/名前/...）になるので、半角の英数字と _ - だけで 64 文字まで。</summary>
    public static bool IsValidClientName(string? name) => name is { Length: > 0 and <= 64 } && ClientNamePattern.IsMatch(name);

    private static readonly Regex ClientNamePattern = new("^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// ファイルや画面から来た値を、使える範囲に直す。null は既定値に、範囲外の数は既定値（レート・バッファは null＝既定）にする。
    /// 古い版のファイル、手で書き換えたファイル、他の PC のプロジェクトを読んだときに、エンジンへおかしな値を渡さないため。
    /// </summary>
    public void Normalize()
    {
        Driver ??= "";
        Device ??= "";
        if (SampleRate is < MinSampleRate or > MaxSampleRate) SampleRate = null;
        if (BufferSize is < MinBufferSize or > MaxBufferSize) BufferSize = null;
        if (OscTcpPort is < 0 or > 65535) OscTcpPort = DefaultOscPort;
        if (OscUdpPort is < 0 or > 65535) OscUdpPort = DefaultOscPort;
        ClientName = IsValidClientName(ClientName?.Trim()) ? ClientName!.Trim() : DefaultClientName;
        PluginFolders = (PluginFolders ?? DefaultPluginFolders())
            .Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        InputLeft = Math.Max(0, InputLeft);
        InputRight = Math.Max(0, InputRight);
        OutputLeft = Math.Max(0, OutputLeft);
        OutputRight = Math.Max(0, OutputRight);
        Theme = NormalizeTheme(Theme);
        Language = NormalizeLanguage(Language);
    }

    /// <summary>複製（失敗したときに元へ戻すために使う）。</summary>
    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.PluginFolders = [.. PluginFolders];
        return c;
    }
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
    public static SettingsLoad Open(string path) => Open(path, DateTime.Now);

    /// <summary>now は退避先の名前に入れる日時（テストで同じ秒を作るため）。</summary>
    internal static SettingsLoad Open(string path, DateTime now)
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
        string? backup = MoveAside(path, now);
        return new SettingsLoad(new AppSettings(), backup is not null, backup);
    }

    private static AppSettings? Parse(string text)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(text, Json);
        s?.Normalize();
        return s;
    }

    /// <summary>path を &lt;名前&gt;.&lt;日時&gt;.bad.json に移す（同名があれば -2、-3…）。移した先、できなければ null。</summary>
    private static string? MoveAside(string path, DateTime now)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string stem = Path.GetFileNameWithoutExtension(path) + "." + now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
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
