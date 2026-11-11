using System.Net;
using System.Net.Sockets;

namespace CarlaHost.Core;

public enum TotalMixBus { Input, Playback, Output }

/// <summary>
/// RME TotalMix FX の Global OSC（UDP）クライアント。チャンネル名の取得だけを行う。
/// TotalMix は host:sendPort で待ち受け、こちらの receivePort へ #bundle で送り返す。
/// </summary>
public sealed class TotalMixClient : IDisposable
{
    private sealed class BusState
    {
        public readonly Dictionary<int, string> Names = new();
        public readonly HashSet<int> Stereo = new();
    }

    private readonly UdpClient _udp;
    private readonly IPEndPoint _target;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly object _gate = new();
    private readonly BusState[] _buses = [new(), new(), new()];
    private DateTime? _lastReceivedUtc;
    private string? _deviceName;
    private bool _disposed;

    /// <summary>接続（初回受信）・デバイス名・チャンネル名/ステレオ設定が変わったときに、バックグラウンドスレッドで発生する。レベルでは発生しない。</summary>
    public event Action? Changed;

    /// <exception cref="SocketException">receivePort が使用中のとき。</exception>
    /// <exception cref="ArgumentException">host を解決できないとき。</exception>
    public TotalMixClient(string host, int sendPort, int receivePort)
    {
        _target = new IPEndPoint(Resolve(host), sendPort);
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, receivePort));
        try
        {
            // sendall 直後はパケットが大量に来るので受信バッファを広げる
            _udp.Client.ReceiveBufferSize = Math.Max(_udp.Client.ReceiveBufferSize, 1 << 20);
        }
        catch (SocketException) { }
        _loop = Task.Run(ReceiveLoop);
    }

    private static IPAddress Resolve(string host)
    {
        if (!string.IsNullOrWhiteSpace(host))
        {
            try
            {
                if (IPAddress.TryParse(host.Trim(), out var ip)) return ip;
                var addrs = Dns.GetHostAddresses(host.Trim());
                var v4 = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (v4 is not null) return v4;
                if (addrs.Length > 0) return addrs[0];
            }
            catch (SocketException) { }
        }
        throw new ArgumentException($"TotalMix のホスト '{host}' を解決できません。", nameof(host));
    }

    /// <summary>何らかのパケット（レベル・ステータス含む）を最後に受信した時刻。未受信なら null。</summary>
    public DateTime? LastReceivedUtc { get { lock (_gate) return _lastReceivedUtc; } }

    public string? DeviceName { get { lock (_gate) return _deviceName; } }

    /// <summary>チャンネル名の一覧（0 始まり）。不明は ""。ステレオの右側に名前が無ければ左側と同じ名前を返す。</summary>
    public IReadOnlyList<string> GetNames(TotalMixBus bus)
    {
        lock (_gate)
        {
            var st = _buses[(int)bus];
            int max = -1;
            foreach (int n in st.Names.Keys) max = Math.Max(max, n);
            foreach (int n in st.Stereo) max = Math.Max(max, n + 1);
            var list = new string[max + 1];
            for (int i = 0; i <= max; i++) list[i] = st.Names.TryGetValue(i, out var nm) ? nm : "";
            foreach (int n in st.Stereo)
            {
                if (n >= 0 && n + 1 <= max && list[n + 1].Length == 0) list[n + 1] = list[n];
            }
            return list;
        }
    }

    /// <summary>/sendall 1.0 を送り、TotalMix に全状態を再送させる。</summary>
    public void RequestAll()
    {
        byte[] data = Osc.Encode("/sendall", 1.0f);
        _udp.Send(data, data.Length, _target);
    }

    private async Task ReceiveLoop()
    {
        var token = _cts.Token;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var r = await _udp.ReceiveAsync(token).ConfigureAwait(false);
                Handle(r.Buffer);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException)
            {
                // ICMP 到達不能などで ReceiveAsync が例外になることがある。継続する。
                if (token.IsCancellationRequested) break;
            }
            catch (Exception)
            {
                // 解析エラーは無視
            }
        }
    }

    private void Handle(byte[] packet)
    {
        List<OscMessage> msgs;
        try { msgs = Osc.Decode(packet); }
        catch (Exception) { msgs = []; }

        bool changed = false;
        lock (_gate)
        {
            if (_lastReceivedUtc is null) changed = true; // 接続
            _lastReceivedUtc = DateTime.UtcNow;
            foreach (var m in msgs)
                changed |= Apply(m);
        }
        if (changed) RaiseChanged();
    }

    /// <summary>ロック内で呼ぶ。状態が変わったら true。</summary>
    private bool Apply(OscMessage m)
    {
        string[] p = m.Address.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 2 && p[0] == "status" && p[1] == "device")
        {
            if (m.Args.Count > 0 && m.Args[0] is string dev && dev != _deviceName)
            {
                _deviceName = dev;
                return true;
            }
            return false;
        }
        if (p.Length != 3) return false;
        int bus = p[0] switch { "input" => 0, "playback" => 1, "output" => 2, _ => -1 };
        if (bus < 0 || !int.TryParse(p[1], out int n) || n < 0 || m.Args.Count == 0) return false;
        var st = _buses[bus];
        if (p[2] == "name" && m.Args[0] is string name)
        {
            if (st.Names.TryGetValue(n, out var old) && old == name) return false;
            st.Names[n] = name;
            return true;
        }
        if (p[2] == "stereo")
        {
            bool stereo = m.Args[0] switch { float f => f >= 0.5f, int i => i >= 1, _ => false };
            return stereo ? st.Stereo.Add(n) : st.Stereo.Remove(n);
        }
        return false;
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception) { }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _cts.Cancel();
        _udp.Dispose();
        try { _loop.Wait(1000); } catch (Exception) { }
        _cts.Dispose();
    }
}
