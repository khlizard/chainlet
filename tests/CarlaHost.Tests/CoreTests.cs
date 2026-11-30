using CarlaHost.Core;

namespace CarlaHost.Tests;

public class CoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carlahost-test-" + Guid.NewGuid().ToString("N"));

    public CoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Scanner_FindsBundlesFilesAndSkipsInsideBundles()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "a", "Bundle.vst3", "Contents", "x86_64-win"));
        File.WriteAllText(Path.Combine(_dir, "a", "Bundle.vst3", "Contents", "x86_64-win", "Bundle.vst3"), "");
        File.WriteAllText(Path.Combine(_dir, "Single.vst3"), "");
        File.WriteAllText(Path.Combine(_dir, "a", "Synth.clap"), "");
        File.WriteAllText(Path.Combine(_dir, "Old.dll"), "");
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "");

        var r = PluginFileScanner.Scan([_dir, Path.Combine(_dir, "missing")]);

        Assert.Equal(4, r.Count);
        Assert.Contains(r, p => p.Name == "Bundle" && p.Type == "VST3");
        Assert.Contains(r, p => p.Name == "Single" && p.Type == "VST3");
        Assert.Contains(r, p => p.Name == "Synth" && p.Type == "CLAP");
        Assert.Contains(r, p => p.Name == "Old" && p.Type == "VST2");
        Assert.All(r, p => Assert.Equal(_dir, p.Folder));
    }

    [Fact]
    public void Scanner_StopsAtMaxDepth()
    {
        string deep = _dir;
        for (int i = 0; i < PluginFileScanner.MaxDepth + 2; i++) deep = Path.Combine(deep, "d" + i);
        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "Deep.clap"), "");
        Assert.Empty(PluginFileScanner.Scan([_dir]));
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        string path = Path.Combine(_dir, "sub", "settings.json");
        SettingsStore.Save(path, new AppSettings { Driver = "WASAPI", BufferSize = 256, LastProject = "x.carxp", PluginFolders = ["C:\\p"] });
        var s = SettingsStore.Load(path);
        Assert.Equal("WASAPI", s.Driver);
        Assert.Equal(256, s.BufferSize);
        Assert.Null(s.SampleRate);
        Assert.Equal("x.carxp", s.LastProject);
        Assert.Equal(["C:\\p"], s.PluginFolders);
        Assert.Contains("\"oscTcpPort\"", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void Settings_CorruptOrMissing_GivesDefaults(string content)
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, content);
        var s = SettingsStore.Load(path);
        Assert.True(s.OscEnabled);
        Assert.False(s.OscAllowRemote); // 既定はこの PC からだけ
        Assert.Equal(22752, s.OscTcpPort);
        Assert.Equal("Chainlet", s.ClientName);

        var missing = SettingsStore.Load(Path.Combine(_dir, "nope.json"));
        Assert.Equal(22752, missing.OscUdpPort);
        Assert.Equal(content, File.ReadAllText(path)); // Load はファイルに触らない
    }

    [Fact]
    public void Settings_Open_Missing_GivesDefaultsAndWritable()
    {
        var r = SettingsStore.Open(Path.Combine(_dir, "settings.json"));
        Assert.True(r.Writable);
        Assert.Null(r.BackupPath);
        Assert.Equal(22752, r.Settings.OscTcpPort);
    }

    [Fact]
    public void Settings_Open_Valid_KeepsValues()
    {
        string path = Path.Combine(_dir, "settings.json");
        SettingsStore.Save(path, new AppSettings { Driver = "ASIO" });
        var r = SettingsStore.Open(path);
        Assert.True(r.Writable);
        Assert.Null(r.BackupPath);
        Assert.Equal("ASIO", r.Settings.Driver);
        Assert.True(File.Exists(path));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void Settings_Open_Corrupt_MovesAsideAndGivesDefaults(string content)
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, content);
        var first = SettingsStore.Open(path);
        Assert.True(first.Writable);
        Assert.NotNull(first.BackupPath);
        Assert.False(File.Exists(path));
        Assert.Equal(content, File.ReadAllText(first.BackupPath!));
        Assert.EndsWith(".bad.json", first.BackupPath);
        Assert.Equal("Chainlet", first.Settings.ClientName);

        // 同じ秒に続けて壊れていても、前の退避を上書きしない
        File.WriteAllText(path, "second");
        var second = SettingsStore.Open(path);
        Assert.NotNull(second.BackupPath);
        Assert.NotEqual(first.BackupPath, second.BackupPath);
        Assert.Equal(content, File.ReadAllText(first.BackupPath!));
        Assert.Equal("second", File.ReadAllText(second.BackupPath!));
    }

    [Fact]
    public void Settings_Open_Locked_IsNotWritableAndLeavesFile()
    {
        string path = Path.Combine(_dir, "settings.json");
        SettingsStore.Save(path, new AppSettings { Driver = "ASIO" });
        string before = File.ReadAllText(path);
        SettingsLoad r;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            r = SettingsStore.Open(path);
        Assert.False(r.Writable);
        Assert.Null(r.BackupPath);
        Assert.Equal("", r.Settings.Driver);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void AtomicFile_WritesAndOverwrites_WithoutLeavingTempFiles()
    {
        string path = Path.Combine(_dir, "sub", "a.json");
        AtomicFile.WriteAllText(path, "日本語 1");
        Assert.Equal("日本語 1", File.ReadAllText(path));
        AtomicFile.WriteAllText(path, "2");
        Assert.Equal("2", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(Path.Combine(_dir, "sub")));
        Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]); // BOM を付けない
    }

    [Fact]
    public void AtomicFile_TargetLocked_ThrowsAndLeavesNoTempFile()
    {
        string path = Path.Combine(_dir, "a.json");
        File.WriteAllText(path, "old");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.ThrowsAny<IOException>(() => AtomicFile.WriteAllText(path, "new"));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Settings_RoutingMissingKeys_LoadDefaults()
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ \"driver\": \"ASIO\" }");
        var s = SettingsStore.Load(path);
        Assert.Equal(1, s.InputLeft);
        Assert.Equal(2, s.InputRight);
        Assert.Equal(1, s.OutputLeft);
        Assert.Equal(2, s.OutputRight);
    }

    [Fact]
    public void Settings_RoutingRoundTrip_KeepsValues()
    {
        string path = Path.Combine(_dir, "settings.json");
        SettingsStore.Save(path, new AppSettings { InputLeft = 3, InputRight = 0, OutputLeft = 5, OutputRight = 6 });
        var s = SettingsStore.Load(path);
        Assert.Equal((3, 0, 5, 6), (s.InputLeft, s.InputRight, s.OutputLeft, s.OutputRight));
    }

    [Theory]
    [InlineData("{ \"driver\": \"ASIO\" }", "auto")]
    [InlineData("{ \"theme\": \"dark\" }", "dark")]
    [InlineData("{ \"theme\": \"light\" }", "light")]
    [InlineData("{ \"theme\": \"neon\" }", "auto")]
    [InlineData("{ \"theme\": null }", "auto")]
    public void Settings_Theme_LoadsKnownValuesOnly(string json, string expected)
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, json);
        Assert.Equal(expected, SettingsStore.Load(path).Theme);
    }

    [Fact]
    public void Settings_ThemeRoundTrip_KeepsValue()
    {
        string path = Path.Combine(_dir, "settings.json");
        SettingsStore.Save(path, new AppSettings { Theme = "dark" });
        Assert.Equal("dark", SettingsStore.Load(path).Theme);
    }

    [Fact]
    public void ProjectFile_RoundTrip_KeepsSettingsAndRack()
    {
        string path = Path.Combine(_dir, "sub", "p.chainlet");
        var settings = new ProjectSettings
        {
            Driver = "ASIO", Device = "デバイス A", SampleRate = 48000, BufferSize = null,
            InputLeft = 1, InputRight = 0, OutputLeft = 11, OutputRight = 12,
            OscEnabled = false, OscTcpPort = 1111, OscUdpPort = 2222, ClientName = "X",
        };
        string rack = "<?xml version='1.0' encoding='UTF-8'?>\n<CARLA-PROJECT VERSION='2.0'>\n \"quoted\" 日本語\n</CARLA-PROJECT>\n";
        ProjectFile.Save(path, new ProjectFile { Settings = settings, Rack = rack });

        var f = ProjectFile.Load(path);
        Assert.Equal(settings, f.Settings);
        Assert.Equal(rack, f.Rack);
        Assert.Equal(ProjectFile.CurrentVersion, f.Version);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("{ \"format\": \"other\", \"version\": 1, \"rack\": \"x\" }")]
    [InlineData("{ \"format\": \"chainlet-project\", \"version\": 2, \"rack\": \"x\" }")]
    [InlineData("{ \"format\": \"chainlet-project\", \"version\": 1 }")]
    [InlineData("<?xml version='1.0'?><CARLA-PROJECT/>")]
    public void ProjectFile_Invalid_Throws(string content)
    {
        string path = Path.Combine(_dir, "bad.chainlet");
        File.WriteAllText(path, content);
        Assert.Throws<InvalidDataException>(() => ProjectFile.Load(path));
    }

    [Fact]
    public void ProjectSettings_ApplyTo_LeavesLocalPreferencesAlone()
    {
        var s = new AppSettings { Theme = "dark", PluginFolders = ["C:\\p"], LastProject = "a.chainlet", Driver = "WASAPI" };
        new ProjectSettings { Driver = "ASIO", Device = "D", OutputLeft = 11, OutputRight = 12, ClientName = " " }.ApplyTo(s);

        Assert.Equal(("ASIO", "D", 11, 12), (s.Driver, s.Device, s.OutputLeft, s.OutputRight));
        Assert.Equal("Chainlet", s.ClientName); // 空なら既定
        Assert.Equal("dark", s.Theme);
        Assert.Equal(["C:\\p"], s.PluginFolders);
        Assert.Equal("a.chainlet", s.LastProject);
    }

    [Fact]
    public void ProjectSettings_SameEngineSettings_IgnoresRoutingOnly()
    {
        var a = new ProjectSettings { Driver = "ASIO", Device = "D", InputLeft = 1, OutputLeft = 1 };
        Assert.True(a.SameEngineSettings(a with { InputLeft = 3, InputRight = 0, OutputLeft = 11, OutputRight = 12 }));
        Assert.False(a.SameEngineSettings(a with { Device = "E" }));
        Assert.False(a.SameEngineSettings(a with { OscUdpPort = 9000 }));
        Assert.False(a.SameEngineSettings(a with { ClientName = "Other" }));
    }

    [Fact]
    public void AppLog_AppendsOneLinePerEntry_AndRotatesLargeFiles()
    {
        string dir = Path.Combine(_dir, "logs");
        Directory.CreateDirectory(dir);
        string log = Path.Combine(dir, "chainlet.log");
        File.WriteAllBytes(log, new byte[AppLog.MaxBytes + 1]); // 前回までのログが大きくなっている

        AppLog.Init(dir);
        Assert.True(File.Exists(log + ".old"));
        Assert.Equal(AppLog.MaxBytes + 1, new FileInfo(log + ".old").Length);

        AppLog.Info("一行目");
        AppLog.Error("失敗\n二行に見える内容", new InvalidOperationException("理由"));
        string[] lines = File.ReadAllLines(log);
        Assert.Equal(2, lines.Length);
        Assert.Contains("INFO  一行目", lines[0]);
        Assert.Contains("ERROR 失敗/二行に見える内容", lines[1]);
        Assert.Contains("理由", lines[1]);

        // 小さいファイルは回さない
        AppLog.Rotate(log);
        Assert.True(File.Exists(log));
    }

    [Fact]
    public void AppPaths_MovesOldFolderOnce()
    {
        string root = Path.Combine(_dir, "paths");
        string old = Path.Combine(root, AppPaths.OldAppName);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "settings.json"), "{}");

        string dir = AppPaths.Resolve(root);
        Assert.Equal(Path.Combine(root, AppPaths.AppName), dir);
        Assert.True(File.Exists(Path.Combine(dir, "settings.json")));
        Assert.False(Directory.Exists(old));

        // 新しいフォルダがすでにあれば、旧フォルダには触らない
        Directory.CreateDirectory(old);
        Assert.Equal(dir, AppPaths.Resolve(root));
        Assert.True(Directory.Exists(old));
    }

    [Fact]
    public void AppPaths_NoFolders_ReturnsNewPathWithoutCreating()
    {
        string root = Path.Combine(_dir, "empty");
        Directory.CreateDirectory(root);
        string dir = AppPaths.Resolve(root);
        Assert.Equal(Path.Combine(root, AppPaths.AppName), dir);
        Assert.False(Directory.Exists(dir));
    }

    // 読み込みの記録は、書いたものが読め、読んだら消える（次の起動で一度だけ扱う）
    [Fact]
    public void LoadRecord_WriteThenTake_ReturnsAndDeletes()
    {
        string path = Path.Combine(_dir, "loading.json");
        var record = new LoadRecord
        {
            Pid = 1234, StartedUtc = new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc), Operation = LoadRecord.Startup,
            Stage = LoadRecord.StagePlugin, Driver = "ASIO", Device = "Dev", Project = @"C:\p.chainlet",
            PluginIndex = 2, PluginName = "EQ", Decision = LoadRecord.SkipPlugin,
        };
        LoadRecordStore.Write(path, record);
        Assert.Equal(record, LoadRecordStore.Take(path));
        Assert.False(File.Exists(path));
        Assert.Null(LoadRecordStore.Take(path));
    }

    [Fact]
    public void LoadRecord_Take_BrokenFileIsIgnoredAndDeleted()
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "loading.json");
        File.WriteAllText(path, "{ broken");
        Assert.Null(LoadRecordStore.Take(path));
        Assert.False(File.Exists(path));
    }

    private string WriteRack(params string[] names)
    {
        Directory.CreateDirectory(_dir);
        string path = Path.Combine(_dir, "rack.carxp");
        var plugins = string.Concat(names.Select(n => $"\n <Plugin>\n  <Info>\n   <Type>VST3</Type>\n   <Name>{n}</Name>\n  </Info>\n  <Data><Active>Yes</Active></Data>\n </Plugin>"));
        File.WriteAllText(path, $"<?xml version='1.0' encoding='UTF-8'?>\n<!DOCTYPE CARLA-PROJECT>\n<CARLA-PROJECT VERSION='2.5'>\n <EngineSettings><ProcessMode>Rack</ProcessMode></EngineSettings>{plugins}\n</CARLA-PROJECT>\n");
        return path;
    }

    private static List<string> RackNames(string path) =>
        System.Xml.Linq.XDocument.Load(path).Root!.Elements("Plugin").Select(p => p.Element("Info")!.Element("Name")!.Value).ToList();

    [Fact]
    public void RackXml_RemovePlugin_ByIndex()
    {
        string path = WriteRack("A", "B", "C");
        Assert.True(RackXml.RemovePlugin(path, 1, "B"));
        Assert.Equal(["A", "C"], RackNames(path));
        Assert.Contains("<EngineSettings>", File.ReadAllText(path));
    }

    // 保存後に並べ替えたなどで番号の位置の名前が違うときは、同じ名前のものを外す
    [Fact]
    public void RackXml_RemovePlugin_FallsBackToName()
    {
        string path = WriteRack("A", "B", "C");
        Assert.True(RackXml.RemovePlugin(path, 0, "C"));
        Assert.Equal(["A", "B"], RackNames(path));
    }

    [Fact]
    public void RackXml_RemovePlugin_NotFoundLeavesFile()
    {
        string path = WriteRack("A", "B");
        string before = File.ReadAllText(path);
        Assert.False(RackXml.RemovePlugin(path, 5, "Z"));
        Assert.Equal(before, File.ReadAllText(path));
    }
}
