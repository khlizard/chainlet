using System.Buffers.Binary;
using System.Text;

namespace CarlaHost.Tests;

/// <summary>最小限の OSC 1.0 エンコーダ（テスト用）。</summary>
internal static class OscPacket
{
    /// <summary>アドレス + 型タグ ",if" (int32, float32) のメッセージを作る。</summary>
    public static byte[] EncodeIntFloat(string address, int i, float f)
    {
        using var ms = new MemoryStream();
        WriteString(ms, address);
        WriteString(ms, ",if");
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buf, i);
        ms.Write(buf);
        BinaryPrimitives.WriteSingleBigEndian(buf, f);
        ms.Write(buf);
        return ms.ToArray();
    }

    /// <summary>アドレス + 引数 1 つのメッセージを作る。tag は 'i'（int32）/ 'f'（float32）/ 'T' / 'F'（値なし）。</summary>
    public static byte[] EncodeSingle(string address, char tag, float value = 0)
    {
        using var ms = new MemoryStream();
        WriteString(ms, address);
        WriteString(ms, "," + tag);
        Span<byte> buf = stackalloc byte[4];
        if (tag == 'i') { BinaryPrimitives.WriteInt32BigEndian(buf, (int)value); ms.Write(buf); }
        else if (tag == 'f') { BinaryPrimitives.WriteSingleBigEndian(buf, value); ms.Write(buf); }
        return ms.ToArray();
    }

    /// <summary>アドレスのみ（型タグ ","、引数なし）のメッセージを作る。</summary>
    public static byte[] EncodeNoArgs(string address)
    {
        using var ms = new MemoryStream();
        WriteString(ms, address);
        WriteString(ms, ",");
        return ms.ToArray();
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
