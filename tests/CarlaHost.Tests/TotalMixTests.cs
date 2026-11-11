using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using CarlaHost.Core;

namespace CarlaHost.Tests;

public class TotalMixTests
{
    private static int FreePort()
    {
        using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)u.Client.LocalEndPoint!).Port;
    }

    private static bool WaitFor(Func<bool> cond, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (cond()) return true;
            Thread.Sleep(10);
        }
        return cond();
    }

    private static byte[] Bundle(params byte[][] elements)
    {
        using var ms = new MemoryStream();
        ms.Write("#bundle\0"u8);
        ms.Write(new byte[8]);
        Span<byte> sz = stackalloc byte[4];
        foreach (var e in elements)
        {
            BinaryPrimitives.WriteInt32BigEndian(sz, e.Length);
            ms.Write(sz);
            ms.Write(e);
        }
        return ms.ToArray();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("abcd")]
    [InlineData("abcde")]
    [InlineData("")]
    public void Osc_StringRoundTrip_PaddingEdges(string s)
    {
        byte[] data = Osc.Encode("/x", s, 7);
        Assert.Equal(0, data.Length % 4);
        var m = Assert.Single(Osc.Decode(data));
        Assert.Equal("/x", m.Address);
        Assert.Equal(s, m.Args[0]);
        Assert.Equal(7, m.Args[1]);
    }

    [Fact]
    public void Osc_FloatIntRoundTrip()
    {
        var m = Assert.Single(Osc.Decode(Osc.Encode("/f", 1.5f, -3)));
        Assert.Equal(1.5f, m.Args[0]);
        Assert.Equal(-3, m.Args[1]);
    }

    [Fact]
    public void Osc_Encode_RejectsUnsupportedType()
    {
        Assert.Throws<ArgumentException>(() => Osc.Encode("/x", 1.0));
    }

    [Fact]
    public void Osc_Decode_NestedBundle()
    {
        byte[] inner = Bundle(Osc.Encode("/a", "one"), Osc.Encode("/b", 2.0f));
        byte[] outer = Bundle(inner);
        var msgs = Osc.Decode(outer);
        Assert.Equal(2, msgs.Count);
        Assert.Equal("/a", msgs[0].Address);
        Assert.Equal("one", msgs[0].Args[0]);
        Assert.Equal("/b", msgs[1].Address);
        Assert.Equal(2.0f, msgs[1].Args[0]);
    }

    [Fact]
    public void Osc_Decode_MalformedDoesNotThrow()
    {
        Assert.Empty(Osc.Decode(new byte[] { 1, 2, 3 }));
        byte[] good = Osc.Encode("/a", "x");
        Assert.Empty(Osc.Decode(good.AsSpan(0, 2))); // NUL 終端なし
    }

    [Fact]
    public async Task Client_ReadsNamesFromFakeTotalMix()
    {
        int sendPort = FreePort();
        int recvPort = FreePort();
        using var fake = new UdpClient(new IPEndPoint(IPAddress.Loopback, sendPort));
        using var client = new TotalMixClient("127.0.0.1", sendPort, recvPort);
        int changed = 0;
        client.Changed += () => Interlocked.Increment(ref changed);

        client.RequestAll();
        var req = await fake.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(2));
        var m = Assert.Single(Osc.Decode(req.Buffer));
        Assert.Equal("/sendall", m.Address);
        Assert.Equal(1.0f, m.Args[0]);

        byte[] reply = Bundle(
            Osc.Encode("/status/device", "Fireface Test"),
            Osc.Encode("/input/0/name", "AN 1/2"),
            Osc.Encode("/input/0/stereo", 1.0f),
            Osc.Encode("/input/2/name", "Mic 3"),
            Osc.Encode("/playback/0/name", "PB 1"),
            Osc.Encode("/level/in/0", -12.0f));
        fake.Send(reply, reply.Length, new IPEndPoint(IPAddress.Loopback, recvPort));

        Assert.True(WaitFor(() => client.DeviceName == "Fireface Test" && client.GetNames(TotalMixBus.Playback).Count == 1
            && client.GetNames(TotalMixBus.Input).Count == 3));
        Assert.Equal(new[] { "AN 1/2", "AN 1/2", "Mic 3" }, client.GetNames(TotalMixBus.Input));
        Assert.Equal(new[] { "PB 1" }, client.GetNames(TotalMixBus.Playback));
        Assert.Empty(client.GetNames(TotalMixBus.Output));
        Assert.True(Volatile.Read(ref changed) >= 1);
        Assert.NotNull(client.LastReceivedUtc);
    }

    [Fact]
    public void Client_NoResponse_StaysEmpty()
    {
        using var client = new TotalMixClient("127.0.0.1", FreePort(), FreePort());
        Thread.Sleep(300);
        Assert.Null(client.LastReceivedUtc);
        Assert.Empty(client.GetNames(TotalMixBus.Input));
        Assert.Null(client.DeviceName);
    }

    [Fact]
    public void Client_ReceivePortInUse_Throws()
    {
        int recvPort = FreePort();
        using var first = new TotalMixClient("127.0.0.1", FreePort(), recvPort);
        Assert.Throws<SocketException>(() => new TotalMixClient("127.0.0.1", FreePort(), recvPort));
    }

    [Fact]
    public void Client_Dispose_IsIdempotent()
    {
        var client = new TotalMixClient("127.0.0.1", FreePort(), FreePort());
        client.Dispose();
        client.Dispose();
    }
}
