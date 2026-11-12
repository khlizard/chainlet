using System.Net;
using System.Net.Sockets;
using CarlaHost.Interop;

namespace CarlaHost.Tests;

public class EngineTests
{
    private const string ClientName = "CarlaTest";

    private static CarlaEngine StartDummy(EngineStartOptions? options = null)
    {
        var engine = new CarlaEngine();
        bool ok = engine.Start("Dummy", ClientName, options ?? new EngineStartOptions());
        if (!ok)
        {
            string err = engine.LastError ?? "(null)";
            engine.Dispose();
            Assert.Fail($"エンジン起動に失敗: {err}");
        }
        return engine;
    }

    [Fact]
    public void DriverEnumeration_ContainsRtAudioDriver()
    {
        var drivers = CarlaEngine.GetDriverNames();
        Assert.NotEmpty(drivers);
        Assert.True(drivers.Contains("WASAPI") || drivers.Contains("DirectSound"),
            "ドライバ一覧: " + string.Join(", ", drivers));
    }

    [Fact]
    public void Engine_StartsAndStops_WithDummyDriver()
    {
        using var engine = new CarlaEngine();
        Assert.False(engine.IsRunning);
        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions()), engine.LastError);
        Assert.True(engine.IsRunning);
        Assert.True(engine.Stop(), engine.LastError);
        Assert.False(engine.IsRunning);
    }

    [Fact]
    public void InternalPlugin_ParametersReadAndWrite()
    {
        using var engine = StartDummy();
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        Assert.Equal(1u, engine.PluginCount);

        var info = engine.GetPluginInfo(0);
        Assert.NotNull(info);
        Assert.False(string.IsNullOrEmpty(info.Name));

        Assert.True(engine.GetParameterCount(0) >= 1);
        var p0 = engine.GetParameterInfo(0, 0);
        Assert.NotNull(p0);
        Assert.Equal("Gain", p0.Name);
        Assert.Equal(4f, p0.Max);

        engine.SetParameterValue(0, 0, 2.5f);
        Assert.Equal(2.5f, engine.GetParameterValue(0, 0), 0.001f);
    }

    [Fact]
    public void Osc_SetParameterValue_IsAppliedOnIdle()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);

        string? url = engine.OscUrlUdp;
        Assert.NotNull(url);
        Assert.StartsWith("osc.udp://", url);
        int port = new Uri(url).Port;
        Assert.True(port > 0, "URL: " + url);

        float before = engine.GetParameterValue(0, 0);
        Assert.NotEqual(0.75f, before, 0.001f);

        byte[] packet = OscPacket.EncodeIntFloat($"/{ClientName}/0/set_parameter_value", 0, 0.75f);
        using (var udp = new UdpClient())
            udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, port));

        var deadline = DateTime.UtcNow.AddSeconds(3);
        float value = before;
        while (DateTime.UtcNow < deadline)
        {
            engine.Idle();
            value = engine.GetParameterValue(0, 0);
            if (Math.Abs(value - 0.75f) < 0.001f) break;
            Thread.Sleep(10);
        }
        Assert.Equal(0.75f, value, 0.001f);
    }

    // 引数を 1 つしか送れない送信側（Stream Deck の OSC Remote など）向けの形
    [Theory]
    [InlineData('f', 0.75f, 0.75f)]
    [InlineData('i', 2f, 2f)]
    [InlineData('T', 0f, 1f)]
    public void Osc_SetParameterValue_IndexInAddress_AcceptsSingleValue(char tag, float sent, float expected)
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        int port = new Uri(engine.OscUrlUdp!).Port;

        engine.SetParameterValue(0, 0, 0.25f);
        byte[] packet = OscPacket.EncodeSingle($"/{ClientName}/0/set_parameter_value/0", tag, sent);
        using (var udp = new UdpClient())
            udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, port));

        var deadline = DateTime.UtcNow.AddSeconds(3);
        float value = 0.25f;
        while (DateTime.UtcNow < deadline)
        {
            engine.Idle();
            value = engine.GetParameterValue(0, 0);
            if (Math.Abs(value - expected) < 0.001f) break;
            Thread.Sleep(10);
        }
        Assert.Equal(expected, value, 0.001f);
    }

    // .chainlet の経路：エンジンが書いた carxp を文字列として持ち回り、別の一時ファイルから読み戻す
    [Fact]
    public void Project_RackThroughChainletFile_RoundTrip()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"carlahost-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            using var engine = StartDummy();
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            engine.SetParameterValue(0, 0, 3.0f);
            string tmp = Path.Combine(dir, "save.carxp");
            Assert.True(engine.SaveProject(tmp), engine.LastError);
            string project = Path.Combine(dir, "p.chainlet");
            CarlaHost.Core.ProjectFile.Save(project, new CarlaHost.Core.ProjectFile { Rack = File.ReadAllText(tmp) });

            Assert.True(engine.RemoveAllPlugins(), engine.LastError);
            string restore = Path.Combine(dir, "restore.carxp");
            File.WriteAllText(restore, CarlaHost.Core.ProjectFile.Load(project).Rack);
            Assert.True(engine.LoadProject(restore), engine.LastError);
            for (int i = 0; i < 5; i++) { engine.Idle(); Thread.Sleep(10); }

            Assert.Equal(1u, engine.PluginCount);
            Assert.Equal(3.0f, engine.GetParameterValue(0, 0), 0.001f);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Project_SaveAndLoad_RoundTrip()
    {
        string path = Path.Combine(Path.GetTempPath(), $"carlahost-test-{Guid.NewGuid():N}.carxp");
        try
        {
            using var engine = StartDummy();
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            engine.SetParameterValue(0, 0, 3.0f);
            Assert.True(engine.SaveProject(path), engine.LastError);
            Assert.True(File.Exists(path));

            Assert.True(engine.RemoveAllPlugins(), engine.LastError);
            Assert.Equal(0u, engine.PluginCount);

            Assert.True(engine.LoadProject(path), engine.LastError);
            for (int i = 0; i < 5; i++) { engine.Idle(); Thread.Sleep(10); }

            Assert.Equal(1u, engine.PluginCount);
            Assert.Equal(3.0f, engine.GetParameterValue(0, 0), 0.001f);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static List<(uint, uint, uint, uint)> AudioConnections(CarlaEngine e)
        => e.GetRackConnections()
            .Where(c => (c.GroupA == 1 && c.PortA <= 4) || (c.GroupB == 1 && c.PortB <= 4))
            .Select(c => (c.GroupA, c.PortA, c.GroupB, c.PortB))
            .OrderBy(c => c).ToList();

    [Fact]
    public void Dummy_ReportsTwoInputsAndOutputs()
    {
        using var engine = StartDummy();
        Assert.Equal(2, engine.AudioInputCount);
        Assert.Equal(2, engine.AudioOutputCount);
    }

    [Fact]
    public void SetRackAudioRouting_ConnectsAndReplaces()
    {
        using var engine = StartDummy();

        Assert.True(engine.SetRackAudioRouting(1, 2, 1, 2), engine.LastError);
        Assert.Equal(
            new List<(uint, uint, uint, uint)> { (1, 3, 3, 1), (1, 4, 3, 2), (2, 1, 1, 1), (2, 2, 1, 2) },
            AudioConnections(engine));

        Assert.True(engine.SetRackAudioRouting(2, 0, 2, 1), engine.LastError);
        Assert.Equal(
            new List<(uint, uint, uint, uint)> { (1, 3, 3, 2), (1, 4, 3, 1), (2, 2, 1, 1) },
            AudioConnections(engine));
    }

    [Fact]
    public void ReadRackPeaks_NoPlugins_ReturnsZeros()
    {
        using var engine = StartDummy();
        var peaks = new float[4] { 9, 9, 9, 9 };
        Assert.True(engine.ReadRackPeaks(peaks));
        Assert.All(peaks, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void ReadPeaks_PluginAndOutOfRange()
    {
        using var engine = StartDummy();
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        var peaks = new float[4] { 9, 9, 9, 9 };
        Assert.True(engine.ReadPeaks(0, peaks));
        Assert.All(peaks, v => Assert.Equal(0f, v));
        Assert.False(engine.ReadPeaks(5, peaks));
        Assert.Throws<ArgumentException>(() => engine.ReadPeaks(0, new float[3]));
    }

    [Fact]
    public void ReadRackPeaks_NotRunning_ReturnsFalse()
    {
        using var engine = new CarlaEngine();
        var peaks = new float[4] { 9, 9, 9, 9 };
        Assert.False(engine.ReadRackPeaks(peaks));
        Assert.All(peaks, v => Assert.Equal(0f, v));

        using var started = StartDummy();
        Assert.True(started.Stop(), started.LastError);
        Assert.False(started.ReadRackPeaks(peaks));
    }

    [Fact]
    public void SetRackAudioRouting_SkipsChannelsBeyondCount()
    {
        using var engine = StartDummy();
        Assert.True(engine.SetRackAudioRouting(5, 1, 5, 2), engine.LastError);
        Assert.Equal(
            new List<(uint, uint, uint, uint)> { (1, 4, 3, 2), (2, 1, 1, 2) },
            AudioConnections(engine));
    }
}
