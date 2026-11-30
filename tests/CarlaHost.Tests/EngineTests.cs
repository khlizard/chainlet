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

    // この PC からの OSC は、「この PC からだけ受け付ける」設定でも通る
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Osc_SetParameterValue_IsAppliedOnIdle(bool localOnly)
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0, OscLocalOnly = localOnly });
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

    private static bool SendOscAndWait(CarlaEngine engine, byte[] packet, Func<bool> done)
    {
        int port = new Uri(engine.OscUrlUdp!).Port;
        using (var udp = new UdpClient())
            udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, port));
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            engine.Idle();
            if (done()) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    // この PC の LAN 側のアドレス宛てに送ると、送信元もそのアドレスになる（ループバックではない）。
    // 「この PC からだけ」の設定では無視され、オフなら届く。LAN のアドレスが無い環境では何も確かめない。
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Osc_FromNonLoopbackAddress_FollowsLocalOnlyOption(bool localOnly, bool expectApplied)
    {
        IPAddress? lan = null;
        foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
            foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address)) { lan = ua.Address; break; }
            if (lan is not null) break;
        }
        if (lan is null) return;

        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0, OscLocalOnly = localOnly });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        engine.SetParameterValue(0, 0, 0.25f);
        int port = new Uri(engine.OscUrlUdp!).Port;

        byte[] packet = OscPacket.EncodeIntFloat($"/{ClientName}/0/set_parameter_value", 0, 0.75f);
        using (var udp = new UdpClient(new IPEndPoint(lan, 0)))
            udp.Send(packet, packet.Length, new IPEndPoint(lan, port));

        // 無視される場合も、届く場合と同じだけ待ってから判定する
        var deadline = DateTime.UtcNow.AddSeconds(expectApplied ? 3 : 1);
        float value = 0.25f;
        while (DateTime.UtcNow < deadline)
        {
            engine.Idle();
            value = engine.GetParameterValue(0, 0);
            if (expectApplied && Math.Abs(value - 0.75f) < 0.001f) break;
            Thread.Sleep(10);
        }
        Assert.Equal(expectApplied ? 0.75f : 0.25f, value, 0.001f);
    }

    // 送信側によって値の型が違う（整数・小数・真偽値）ので、どれでも受け付ける
    [Fact]
    public void Osc_SetActiveAndVolume_AcceptAnyNumericType()
    {
        const int paramActive = -2, paramVolume = -4;
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        bool Active() => engine.GetInternalParameterValue(0, paramActive) >= 0.5f;
        string addr = $"/{ClientName}/0/";

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_active", 'i', 1), Active));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_active", 'f', 0f), () => !Active()));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_active", 'T'), Active));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_active", 'F'), () => !Active()));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_active", 'f', 1f), Active));

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_volume", 'f', 0.5f),
            () => Math.Abs(engine.GetInternalParameterValue(0, paramVolume) - 0.5f) < 0.001f));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr + "set_volume", 'i', 1),
            () => Math.Abs(engine.GetInternalParameterValue(0, paramVolume) - 1f) < 0.001f));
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

    // プロジェクトの読み込み中、プラグインごとに「読み込み始め」の通知が、番号と名前つきで同期的に届く
    // （落ちた・固まったときに、どのプラグインかを記録するため）
    [Fact]
    public void Project_Load_ReportsEachPluginBeforeLoading()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"carlahost-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            using var engine = StartDummy();
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            string path = Path.Combine(dir, "two.carxp");
            Assert.True(engine.SaveProject(path), engine.LastError);
            var saved = System.Xml.Linq.XDocument.Load(path).Root!.Elements("Plugin")
                .Select(p => p.Element("Info")!.Element("Name")!.Value).ToList();
            Assert.Equal(2, saved.Count);

            var started = new List<(int Index, string? Name, uint CountThen)>();
            engine.Callback += (_, e) =>
            {
                if (e.Action == EngineCallbackOpcode.ProjectLoadPluginStarted)
                    started.Add((e.Value1, e.ValueString, engine.PluginCount));
            };
            Assert.True(engine.RemoveAllPlugins(), engine.LastError);
            Assert.True(engine.LoadProject(path), engine.LastError);

            Assert.Equal([(0, saved[0], 0u), (1, saved[1], 1u)], started);
            Assert.Equal(2u, engine.PluginCount);

            // 「このプラグインを外して開く」：外したプロジェクトは 1 つだけ読み込む
            started.Clear();
            Assert.True(CarlaHost.Core.RackXml.RemovePlugin(path, 0, saved[0]));
            Assert.True(engine.RemoveAllPlugins(), engine.LastError);
            Assert.True(engine.LoadProject(path), engine.LastError);
            Assert.Equal(1u, engine.PluginCount);
            Assert.Equal([(0, saved[1], 0u)], started);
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

    [Fact]
    public void StartOptionValues_PassDefaultsExplicitly()
    {
        // Carla は前回渡したデバイス名・バッファサイズを覚えているので、「既定」も値として渡し直す
        var values = CarlaEngine.StartOptionValues(new EngineStartOptions()).ToList();
        Assert.Contains((EngineOption.AudioDevice, 0, (string?)""), values);
        Assert.Contains((EngineOption.AudioBufferSize, CarlaEngine.DefaultBufferSize, (string?)null), values);
        Assert.DoesNotContain(values, v => v.Option == EngineOption.AudioSampleRate);

        var chosen = CarlaEngine.StartOptionValues(new EngineStartOptions { AudioDevice = "Speakers", BufferSize = 256, SampleRate = 48000 }).ToList();
        Assert.Contains((EngineOption.AudioDevice, 0, (string?)"Speakers"), chosen);
        Assert.Contains((EngineOption.AudioBufferSize, 256, (string?)null), chosen);
        Assert.Contains((EngineOption.AudioSampleRate, 48000, (string?)null), chosen);
    }

    [Fact]
    public void StartOptionValues_DriverChoosesBuffer_PassesZeroOnlyWhenBufferIsDefault()
    {
        // ドライバ任せ（ASIO）のとき、バッファ「既定」は 0。明示した値はそのまま渡す
        var driverChooses = CarlaEngine.StartOptionValues(new EngineStartOptions { DriverChoosesBuffer = true }).ToList();
        Assert.Contains((EngineOption.AudioBufferSize, 0, (string?)null), driverChooses);

        var explicitSize = CarlaEngine.StartOptionValues(new EngineStartOptions { DriverChoosesBuffer = true, BufferSize = 256 }).ToList();
        Assert.Contains((EngineOption.AudioBufferSize, 256, (string?)null), explicitSize);
    }

    [Fact]
    public void Start_ZeroBuffer_FallsBackTo512OnNonAsioDriver()
    {
        // 0（ドライバ任せ）を渡しても、ASIO 以外では 512 で開く
        using var engine = StartDummy(new EngineStartOptions { DriverChoosesBuffer = true });
        Assert.Equal(512u, engine.BufferSize);
    }

    [Fact]
    public void Start_DefaultBufferSize_ResetsAfterExplicitValue()
    {
        using var engine = new CarlaEngine();
        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions { BufferSize = 256 }), engine.LastError);
        Assert.Equal(256u, engine.BufferSize);
        Assert.True(engine.Stop(), engine.LastError);

        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions()), engine.LastError);
        Assert.Equal((uint)CarlaEngine.DefaultBufferSize, engine.BufferSize);
        Assert.True(engine.Stop(), engine.LastError);
    }

    [Fact]
    public void Project_Load_SkipsMissingPluginButSucceeds()
    {
        // Carla は読めないプラグインを黙って飛ばし、成功を返す（EngineService は Plugin 要素の数と比べて知らせる）
        string path = Path.Combine(Path.GetTempPath(), $"carlahost-test-{Guid.NewGuid():N}.carxp");
        try
        {
            using var engine = StartDummy();
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
            Assert.True(engine.SaveProject(path), engine.LastError);
            Assert.Equal(2, CarlaHost.Core.RackXml.CountPlugins(path));

            // 2 つ目を、存在しない VST3 に書き換える
            var doc = System.Xml.Linq.XDocument.Load(path);
            var info = doc.Root!.Elements("Plugin").Last().Element("Info")!;
            info.SetElementValue("Type", "VST3");
            info.SetElementValue("Binary", @"C:\no\such\plugin.vst3");
            info.SetElementValue("Label", "");
            doc.Save(path);

            Assert.True(engine.RemoveAllPlugins(), engine.LastError);
            Assert.True(engine.LoadProject(path), engine.LastError);
            Assert.Equal(1u, engine.PluginCount);
            Assert.Equal(2, CarlaHost.Core.RackXml.CountPlugins(path));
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
    public void RackActive_SetAndGet_AreIndependentAndKeptAcrossRestart()
    {
        using var engine = new CarlaEngine();
        Assert.True(engine.GetRackActive(true));
        Assert.True(engine.GetRackActive(false));

        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions()), engine.LastError);
        Assert.True(engine.GetRackActive(true));
        Assert.True(engine.GetRackActive(false));

        Assert.True(engine.SetRackActive(true, false));
        Assert.False(engine.GetRackActive(true));
        Assert.True(engine.GetRackActive(false));

        Assert.True(engine.SetRackActive(false, false));
        Assert.True(engine.SetRackActive(true, true));
        Assert.True(engine.GetRackActive(true));
        Assert.False(engine.GetRackActive(false));

        // 止めても、起動し直しても、状態は残る（出力を切ったまま再起動しても音が漏れない）
        Assert.True(engine.Stop(), engine.LastError);
        Assert.True(engine.GetRackActive(true));
        Assert.False(engine.GetRackActive(false));

        // 停止中の変更も、次の起動に効く
        Assert.True(engine.SetRackActive(true, false));

        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions()), engine.LastError);
        Assert.False(engine.GetRackActive(true));
        Assert.False(engine.GetRackActive(false));
        Assert.True(engine.Stop(), engine.LastError);

        // 新しいインスタンスは両方 ON から始まる
        using var fresh = new CarlaEngine();
        Assert.True(fresh.GetRackActive(true));
        Assert.True(fresh.GetRackActive(false));
    }

    // NaN や無限大は範囲の丸めをすり抜けて音声処理に入るので、OSC では受け付けない
    [Fact]
    public void Osc_NonFiniteValue_IsIgnored()
    {
        const int paramVolume = -4;
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        string addr = $"/{ClientName}/0/set_volume";

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'f', 0.5f),
            () => Math.Abs(engine.GetInternalParameterValue(0, paramVolume) - 0.5f) < 0.001f));

        // 同じ送信元からの UDP は順に処理されるので、後続の 0.25 が反映された時点で NaN / ∞ も処理済み
        int port = new Uri(engine.OscUrlUdp!).Port;
        using (var udp = new UdpClient())
        {
            foreach (float bad in new[] { float.NaN, float.PositiveInfinity })
            {
                byte[] packet = OscPacket.EncodeSingle(addr, 'f', bad);
                udp.Send(packet, packet.Length, new IPEndPoint(IPAddress.Loopback, port));
                var until = DateTime.UtcNow.AddMilliseconds(200);
                while (DateTime.UtcNow < until) { engine.Idle(); Thread.Sleep(10); }
                Assert.Equal(0.5f, engine.GetInternalParameterValue(0, paramVolume), 0.001f);
            }
        }

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'f', 0.25f),
            () => Math.Abs(engine.GetInternalParameterValue(0, paramVolume) - 0.25f) < 0.001f));
    }

    [Fact]
    public void Osc_RackSetActive_AcceptsNumericTypes()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        string addr = $"/{ClientName}/input/set_active";

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'i', 0), () => !engine.GetRackActive(true)));
        Assert.True(engine.GetRackActive(false));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'f', 1f), () => engine.GetRackActive(true)));

        string outAddr = $"/{ClientName}/output/set_active";
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(outAddr, 'F'), () => !engine.GetRackActive(false)));
        Assert.True(engine.GetRackActive(true));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(outAddr, 'T'), () => engine.GetRackActive(false)));
    }

    [Fact]
    public void Osc_RackToggleActive_NoArgOrNonZeroToggles_ZeroDoesNothing()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        string toggle = $"/{ClientName}/output/toggle_active";

        Assert.True(SendOscAndWait(engine, OscPacket.EncodeNoArgs(toggle), () => !engine.GetRackActive(false)));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(toggle, 'i', 1), () => engine.GetRackActive(false)));

        // 引数 0 は何もしない。同じ送信元からの UDP は順に処理されるので、後続の input/set_active が
        // 反映された時点で、先行する toggle (0) も処理済み。
        byte[] zero = OscPacket.EncodeSingle(toggle, 'i', 0);
        byte[] sentinel = OscPacket.EncodeSingle($"/{ClientName}/input/set_active", 'i', 0);
        int port = new Uri(engine.OscUrlUdp!).Port;
        using (var udp = new UdpClient())
        {
            udp.Send(zero, zero.Length, new IPEndPoint(IPAddress.Loopback, port));
            udp.Send(sentinel, sentinel.Length, new IPEndPoint(IPAddress.Loopback, port));
        }
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && engine.GetRackActive(true))
        {
            engine.Idle();
            Thread.Sleep(10);
        }
        Assert.False(engine.GetRackActive(true));
        Assert.True(engine.GetRackActive(false));

        // 入力側も引数なしで切り替わる
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeNoArgs($"/{ClientName}/input/toggle_active"), () => engine.GetRackActive(true)));
    }

    // パラメータを最小値と最大値の間で切り替える（押すたびに切り替えるボタン向け）
    [Fact]
    public void Osc_ToggleParameter_FlipsBetweenMinAndMax()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        var info = engine.GetParameterInfo(0, 0);
        Assert.NotNull(info);
        float min = (float)info!.Min, max = (float)info.Max;
        Assert.True(max > min);
        bool Near(float v) => Math.Abs(engine.GetParameterValue(0, 0) - v) < 0.001f;
        string addr = $"/{ClientName}/0/toggle_parameter/0";

        engine.SetParameterValue(0, 0, min);
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeNoArgs(addr), () => Near(max)));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'i', 2), () => Near(min)));

        // 値 0 は無視する。続けて送った別の命令が反映された時点で、0 の方も処理済み
        engine.SetParameterValue(0, 0, min);
        int port = new Uri(engine.OscUrlUdp!).Port;
        using (var udp = new UdpClient())
        {
            byte[] zero = OscPacket.EncodeSingle(addr, 'f', 0f);
            udp.Send(zero, zero.Length, new IPEndPoint(IPAddress.Loopback, port));
        }
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle($"/{ClientName}/0/set_active", 'i', 0),
            () => engine.GetInternalParameterValue(0, -2) < 0.5f));
        Assert.True(Near(min));

        // 範囲外の番号は無視する
        Assert.False(SendOscAndWait(engine, OscPacket.EncodeNoArgs($"/{ClientName}/0/toggle_parameter/999"), () => !Near(min)));
    }

    [Fact]
    public void Osc_PluginToggleActive_FlipsWithBoolOrNoArg()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        const int paramActive = -2;
        bool Active() => engine.GetInternalParameterValue(0, paramActive) >= 0.5f;
        string addr = $"/{ClientName}/0/toggle_active";

        bool start = Active();
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'T'), () => Active() != start));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeNoArgs(addr), () => Active() == start));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeSingle(addr, 'T'), () => Active() != start));
        Assert.True(SendOscAndWait(engine, OscPacket.EncodeNoArgs(addr), () => Active() == start));
    }

    [Fact]
    public void CallbackFromOsc_IsTrueOnlyForOscDrivenChanges()
    {
        using var engine = StartDummy(new EngineStartOptions { OscEnabled = true, OscUdpPort = 0, OscTcpPort = 0 });
        var events = new System.Collections.Concurrent.ConcurrentQueue<EngineCallbackEventArgs>();
        engine.Callback += (_, e) => events.Enqueue(e);

        // プラグイン追加（OSC なし）
        Assert.True(engine.AddInternalPlugin("audiogain_s"), engine.LastError);
        Assert.Contains(events, e => e.Action == EngineCallbackOpcode.PluginAdded);
        Assert.All(events, e => Assert.False(e.FromOsc, $"{e.Action}"));

        // API 呼び出し
        events.Clear();
        engine.SetActive(0, false);
        // API からの変更ではコールバックは来ない（来た場合も OSC 由来にはならない）
        Assert.All(events, e => Assert.False(e.FromOsc, $"{e.Action}"));

        // OSC
        events.Clear();
        float before = engine.GetParameterValue(0, 0);
        Assert.NotEqual(0.75f, before, 0.001f);
        byte[] packet = OscPacket.EncodeIntFloat($"/{ClientName}/0/set_parameter_value", 0, 0.75f);
        Assert.True(SendOscAndWait(engine, packet, () => Math.Abs(engine.GetParameterValue(0, 0) - 0.75f) < 0.001f));
        var oscEvents = events.Where(e => e.Action == EngineCallbackOpcode.ParameterValueChanged && e.PluginId == 0).ToList();
        Assert.NotEmpty(oscEvents);
        Assert.All(oscEvents, e => Assert.True(e.FromOsc));

        // OSC の処理が終わった後の API 呼び出しは false に戻る
        events.Clear();
        engine.SetParameterValue(0, 0, 1.5f);
        Assert.All(events, e => Assert.False(e.FromOsc, $"{e.Action}"));
    }

    [Fact]
    public void SetLogFile_CreatesFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"carlahost-log-{Guid.NewGuid():N}.log");
        try
        {
            Assert.False(CarlaEngine.SetLogFile(""));
            // 開けないパスでは失敗し、出力先は変わらない（その後の切り替えも効く）
            Assert.False(CarlaEngine.SetLogFile(Path.Combine(Path.GetTempPath(), $"no-such-dir-{Guid.NewGuid():N}", "x.log")));
            Assert.True(CarlaEngine.SetLogFile(path));
            using var engine = StartDummy();
            Assert.True(engine.Stop(), engine.LastError);
            Assert.True(File.Exists(path));
        }
        finally
        {
            // stdout/stderr として開いたままなので削除に失敗することがある
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void GetRuntimeInfo_ReturnsValuesWhileRunning()
    {
        using var engine = new CarlaEngine();
        Assert.Equal((0f, 0u), engine.GetRuntimeInfo());

        Assert.True(engine.Start("Dummy", ClientName, new EngineStartOptions()), engine.LastError);
        Thread.Sleep(100);
        var (load, _) = engine.GetRuntimeInfo();
        Assert.InRange(load, 0f, 100f);
        engine.ClearXruns();
        Assert.Equal(0u, engine.GetRuntimeInfo().Xruns);

        Assert.True(engine.Stop(), engine.LastError);
        Assert.Equal((0f, 0u), engine.GetRuntimeInfo());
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
