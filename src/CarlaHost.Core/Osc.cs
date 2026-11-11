using System.Buffers.Binary;
using System.Text;

namespace CarlaHost.Core;

/// <summary>OSC メッセージ。Args は float / int / string のいずれか。</summary>
public sealed record OscMessage(string Address, IReadOnlyList<object> Args);

/// <summary>最小限の OSC 1.0 エンコーダ / デコーダ（#bundle の入れ子に対応）。</summary>
public static class Osc
{
    /// <summary>メッセージを組み立てる。引数は float / int / string のみ。</summary>
    public static byte[] Encode(string address, params object[] args)
    {
        ArgumentNullException.ThrowIfNull(address);
        args ??= [];
        using var ms = new MemoryStream();
        WriteString(ms, address);
        var tags = new StringBuilder(",");
        foreach (object a in args)
        {
            tags.Append(a switch
            {
                float => 'f',
                int => 'i',
                string => 's',
                _ => throw new ArgumentException($"OSC 引数に使えない型です: {a?.GetType().Name ?? "null"}"),
            });
        }
        WriteString(ms, tags.ToString());
        Span<byte> buf = stackalloc byte[4];
        foreach (object a in args)
        {
            switch (a)
            {
                case float f:
                    BinaryPrimitives.WriteSingleBigEndian(buf, f);
                    ms.Write(buf);
                    break;
                case int i:
                    BinaryPrimitives.WriteInt32BigEndian(buf, i);
                    ms.Write(buf);
                    break;
                case string s:
                    WriteString(ms, s);
                    break;
            }
        }
        return ms.ToArray();
    }

    /// <summary>パケットを解析する。バンドルは平坦化し、壊れた要素は読み飛ばす。</summary>
    public static List<OscMessage> Decode(ReadOnlySpan<byte> packet)
    {
        var result = new List<OscMessage>();
        DecodeInto(packet, result, 0);
        return result;
    }

    private static readonly byte[] BundleTag = "#bundle\0"u8.ToArray();

    private static void DecodeInto(ReadOnlySpan<byte> data, List<OscMessage> result, int depth)
    {
        if (data.Length == 0 || depth > 16) return;
        if (data.Length >= 16 && data[..8].SequenceEqual(BundleTag))
        {
            int pos = 16; // "#bundle\0" + timetag
            while (pos + 4 <= data.Length)
            {
                int size = BinaryPrimitives.ReadInt32BigEndian(data[pos..]);
                pos += 4;
                if (size <= 0 || size > data.Length - pos) return;
                DecodeInto(data.Slice(pos, size), result, depth + 1);
                pos += size;
            }
            return;
        }
        var msg = DecodeMessage(data);
        if (msg is not null) result.Add(msg);
    }

    private static OscMessage? DecodeMessage(ReadOnlySpan<byte> data)
    {
        int pos = 0;
        if (!TryReadString(data, ref pos, out string address) || address.Length == 0 || address[0] != '/') return null;
        var args = new List<object>();
        if (pos >= data.Length) return new OscMessage(address, args); // 型タグ省略（旧仕様）
        if (!TryReadString(data, ref pos, out string tags) || tags.Length == 0 || tags[0] != ',') return null;
        for (int t = 1; t < tags.Length; t++)
        {
            switch (tags[t])
            {
                case 'f':
                    if (pos + 4 > data.Length) return new OscMessage(address, args);
                    args.Add(BinaryPrimitives.ReadSingleBigEndian(data[pos..]));
                    pos += 4;
                    break;
                case 'i':
                    if (pos + 4 > data.Length) return new OscMessage(address, args);
                    args.Add(BinaryPrimitives.ReadInt32BigEndian(data[pos..]));
                    pos += 4;
                    break;
                case 's':
                    if (!TryReadString(data, ref pos, out string s)) return new OscMessage(address, args);
                    args.Add(s);
                    break;
                default:
                    return new OscMessage(address, args); // 未知の型タグ: 以降の引数は解析しない
            }
        }
        return new OscMessage(address, args);
    }

    /// <summary>OSC 文字列を読む。null 終端 + 4 バイト境界までのパディングを消費する。</summary>
    private static bool TryReadString(ReadOnlySpan<byte> data, ref int pos, out string value)
    {
        value = "";
        if (pos >= data.Length) return false;
        int nul = data[pos..].IndexOf((byte)0);
        if (nul < 0) return false;
        value = Encoding.UTF8.GetString(data.Slice(pos, nul));
        int next = pos + (nul / 4 + 1) * 4;
        pos = Math.Min(next, data.Length);
        return true;
    }

    /// <summary>OSC 文字列: null 終端し、4 バイト境界までパディングする。</summary>
    private static void WriteString(MemoryStream ms, string s)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(s);
        ms.Write(bytes);
        int pad = 4 - (bytes.Length % 4); // 1..4（null 終端を必ず含む）
        for (int k = 0; k < pad; k++) ms.WriteByte(0);
    }
}
