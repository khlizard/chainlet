using CarlaHost.Core;
using CarlaHost.Interop;

namespace CarlaHost.Tests;

public class Vst3CatalogTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "carlahost-test-" + Guid.NewGuid().ToString("N"));

    public Vst3CatalogTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private string CachePath => Path.Combine(_dir, "cache", "vst3-classes.json");

    private string MakeFile(string name, string content = "x")
    {
        string p = Path.Combine(_dir, name);
        File.WriteAllText(p, content);
        return p;
    }

    private static PluginFile Vst3(string path) => new(path, Path.GetFileNameWithoutExtension(path), "VST3", Path.GetDirectoryName(path)!);

    private sealed class FakeScanner
    {
        public int Calls;
        public Func<string, Vst3ScanResult> Result = _ => new Vst3ScanResult(false, new(), "none");

        public Task<Vst3ScanResult> Scan(string path, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(Result(path));
        }
    }

    [Fact]
    public void FormatClassId_MatchesCarlaTuid2str()
    {
        byte[] b = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        Assert.Equal("0x00010203,0x04050607,0x08090A0B,0x0C0D0E0F", Vst3ClassReader.FormatClassId(b));
    }

    [Fact]
    public async Task Expand_MultiClassFileBecomesOneEntryPerClass()
    {
        string shell = MakeFile("WaveShell.vst3");
        var sc = new FakeScanner
        {
            Result = _ => new Vst3ScanResult(true,
            [
                new("Zeta", "0x1,0x2,0x3,0x4", "Waves"),
                new("Alpha", "0x5,0x6,0x7,0x8", ""),
            ], null),
        };
        var cache = Vst3ClassCache.Load(CachePath);

        var r = await PluginCatalog.ExpandAsync([Vst3(shell)], cache, sc.Scan);

        Assert.Equal(2, r.Count);
        Assert.Equal("Alpha", r[0].Name);
        Assert.Equal("0x5,0x6,0x7,0x8", r[0].Label);
        Assert.Null(r[0].Vendor);
        Assert.Equal("Zeta", r[1].Name);
        Assert.Equal("Waves", r[1].Vendor);
        Assert.All(r, p => { Assert.Equal(shell, p.Path); Assert.Equal("VST3", p.Type); });
    }

    [Fact]
    public async Task Expand_FailedScanKeepsFileEntry_AndNonVst3PassesThrough()
    {
        string bad = MakeFile("Broken.vst3");
        string clap = MakeFile("Synth.clap");
        var sc = new FakeScanner();
        var cache = Vst3ClassCache.Load(CachePath);
        var files = new List<PluginFile>
        {
            Vst3(bad),
            new(clap, "Synth", "CLAP", _dir),
        };

        var r = await PluginCatalog.ExpandAsync(files, cache, sc.Scan);

        Assert.Equal(1, sc.Calls);
        Assert.Equal(2, r.Count);
        Assert.Contains(r, p => p.Name == "Broken" && p.Label is null);
        Assert.Contains(r, p => p.Name == "Synth" && p.Type == "CLAP" && p.Label is null);
    }

    [Fact]
    public async Task Expand_UsesCacheWhileUnchanged_AndRescansAfterChange()
    {
        string f = MakeFile("A.vst3", "one");
        var sc = new FakeScanner { Result = _ => new Vst3ScanResult(true, [new("P", "0x1,0x2,0x3,0x4", "V")], null) };
        var cache = Vst3ClassCache.Load(CachePath);

        await PluginCatalog.ExpandAsync([Vst3(f)], cache, sc.Scan);
        await PluginCatalog.ExpandAsync([Vst3(f)], cache, sc.Scan);
        Assert.Equal(1, sc.Calls);

        File.WriteAllText(f, "changed content");
        await PluginCatalog.ExpandAsync([Vst3(f)], cache, sc.Scan);
        Assert.Equal(2, sc.Calls);
    }

    [Fact]
    public async Task Expand_FailuresAreCachedToo()
    {
        string f = MakeFile("Bad.vst3");
        var sc = new FakeScanner();
        var cache = Vst3ClassCache.Load(CachePath);

        await PluginCatalog.ExpandAsync([Vst3(f)], cache, sc.Scan);
        await PluginCatalog.ExpandAsync([Vst3(f)], cache, sc.Scan);

        Assert.Equal(1, sc.Calls);
    }

    [Fact]
    public async Task Cache_IsSavedAndReloadedFromDisk()
    {
        string f = MakeFile("A.vst3");
        var sc = new FakeScanner { Result = _ => new Vst3ScanResult(true, [new("P", "0x1,0x2,0x3,0x4", "V")], null) };
        await PluginCatalog.ExpandAsync([Vst3(f)], Vst3ClassCache.Load(CachePath), sc.Scan);
        Assert.True(File.Exists(CachePath));

        var fresh = Vst3ClassCache.Load(CachePath);
        var r = await PluginCatalog.ExpandAsync([Vst3(f)], fresh, sc.Scan);

        Assert.Equal(1, sc.Calls);
        Assert.Equal("P", Assert.Single(r).Name);
    }

    [Fact]
    public async Task Expand_HidesVst2WhenSameVst3Exists()
    {
        string ott3 = MakeFile("OTT.vst3");
        string alter3 = MakeFile("LittleAlterBoy.vst3");
        string iris3 = MakeFile("iZotope Iris 2.vst3");
        string broken3 = MakeFile("Broken.vst3");
        var sc = new FakeScanner
        {
            Result = p => Path.GetFileNameWithoutExtension(p) switch
            {
                "OTT" => new Vst3ScanResult(true, [new("OTT", "0x1,0x1,0x1,0x1", "Xfer Records")], null),
                "LittleAlterBoy" => new Vst3ScanResult(true, [new("Little AlterBoy", "0x2,0x2,0x2,0x2", "Soundtoys")], null),
                "iZotope Iris 2" => new Vst3ScanResult(true, [new("iZotope Iris 2", "0x3,0x3,0x3,0x3", "iZotope, Inc.")], null),
                _ => new Vst3ScanResult(false, new(), "load failed"),
            },
        };
        PluginFile Vst2(string name) => new(Path.Combine(_dir, name + ".dll"), name, "VST2", _dir);
        var files = new List<PluginFile>
        {
            Vst3(ott3), Vst3(alter3), Vst3(iris3), Vst3(broken3),
            Vst2("OTT_x64"), Vst2("LittleAlterBoy"), Vst2("iZIris2"), Vst2("iZotope Iris 2"),
            Vst2("Broken"),     // VST3 が読めなかったので VST2 を残す
            Vst2("Other Synth"), // VST3 がないので残す
        };

        var r = await PluginCatalog.ExpandAsync(files, Vst3ClassCache.Load(CachePath), sc.Scan);

        Assert.Equal(["Broken", "Other Synth"], r.Where(p => p.Type == "VST2").Select(p => p.Name).Order().ToArray());
        Assert.Equal(4, r.Count(p => p.Type == "VST3"));
    }

    [Fact]
    public void Cache_CorruptFileLoadsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
        File.WriteAllText(CachePath, "{ not json");

        var cache = Vst3ClassCache.Load(CachePath);

        Assert.Null(cache.TryGet(Path.Combine(_dir, "none.vst3")));
    }
}
