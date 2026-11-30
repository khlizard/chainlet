using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace CarlaHost.Core;

/// <summary>
/// 読み込み（エンジンの起動、プロジェクトの読み込み、プラグインの追加など）がどこまで進んだかの記録。
/// 読み込みの間だけ loading.json に置き、終わったら消す。次の起動で残っていれば、前回はその途中で終わった（落ちた・固まった）ということ。
/// </summary>
public sealed record LoadRecord
{
    // Operation
    public const string Startup = "startup";
    public const string OpenProject = "openProject";
    public const string ApplyAudio = "applyAudio";
    public const string AddPlugin = "addPlugin";
    public const string ProbeDevice = "probeDevice";

    // Stage
    public const string StageEngine = "engine";
    public const string StagePlugin = "plugin";

    // Decision（固まったときにユーザーが選び、起動し直した後に使う）
    public const string SkipPlugin = "skipPlugin";
    public const string NoEngine = "noEngine";
    public const string NoProject = "noProject";
    public const string Restart = "restart";

    public int Pid { get; init; }
    public DateTime StartedUtc { get; init; }
    public string Operation { get; init; } = "";
    /// <summary>"" はまだ段階に入っていない。</summary>
    public string Stage { get; init; } = "";
    public string? Driver { get; init; }
    public string? Device { get; init; }
    /// <summary>読み込んでいたプロジェクト（保存済みのファイル）。無ければ null。</summary>
    public string? Project { get; init; }
    /// <summary>プロジェクトの中の何番目のプラグインか（0 から）。プロジェクト外のときは -1。</summary>
    public int PluginIndex { get; init; } = -1;
    public string? PluginName { get; init; }
    public string? Decision { get; init; }
}

public static class LoadRecordStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>書き込みはディスクまで届けてから返す（直後に落ちても残るように）。失敗しても例外は出さない。</summary>
    public static void Write(string path, LoadRecord record)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough);
            JsonSerializer.Serialize(fs, record, Options);
            fs.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>残っている記録を読んで消す。無い・読めないときは null。</summary>
    public static LoadRecord? Take(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<LoadRecord>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
        finally
        {
            Delete(path);
        }
    }
}

/// <summary>Carla のプロジェクト（.carxp、.chainlet のラック部分）の XML を扱う。</summary>
public static class RackXml
{
    /// <summary>
    /// プロジェクトの index 番目（"Plugin" 要素だけを 0 から数える）のプラグインを外して上書きする。
    /// その位置の名前が name と違えば、同じ名前の最初のプラグインを外す（保存後に並べ替えた場合など）。
    /// 外したら true。見つからない・読めないときは false で、ファイルは変えない。
    /// </summary>
    /// <summary>プロジェクトのプラグインの数（ルート直下の Plugin 要素）。読めなければ 0。</summary>
    public static int CountPlugins(string path)
    {
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null });
            return XDocument.Load(reader).Root?.Elements("Plugin").Count() ?? 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return 0;
        }
    }

    public static bool RemovePlugin(string path, int index, string? name)
    {
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null });
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return false;
        }
        var plugins = doc.Root?.Elements("Plugin").ToList() ?? [];
        static string? NameOf(XElement p) => p.Element("Info")?.Element("Name")?.Value;

        XElement? target = null;
        if (index >= 0 && index < plugins.Count && (name is null || NameOf(plugins[index]) == name))
            target = plugins[index];
        else if (name is not null)
            target = plugins.FirstOrDefault(p => NameOf(p) == name);
        if (target is null) return false;

        target.Remove();
        try
        {
            // 途中で落ちても元のファイルが壊れないよう、文字列にしてから一時ファイル経由で書く
            var text = new Utf8StringWriter();
            using (var writer = XmlWriter.Create(text))
                doc.Save(writer);
            AtomicFile.WriteAllText(path, text.ToString());
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>XML 宣言に encoding="utf-8" と書かせるための StringWriter（既定は utf-16 になる）。</summary>
internal sealed class Utf8StringWriter : StringWriter
{
    public override System.Text.Encoding Encoding => new System.Text.UTF8Encoding(false);
}
