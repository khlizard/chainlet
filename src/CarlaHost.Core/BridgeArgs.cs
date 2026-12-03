using System.Text.Json;

namespace CarlaHost.Core;

/// <summary>
/// 画面から届いた JSON 要求の引数を取り出し、型と範囲を確かめる。
/// 不正なときは、画面にそのまま出せる日本語の <see cref="ArgumentException"/> を投げる。
/// </summary>
public static class BridgeArgs
{
    public static JsonElement Prop(JsonElement a, string n)
    {
        if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty(n, out var v))
            throw new ArgumentException("引数がありません: " + n);
        return v;
    }

    public static int Int(JsonElement a, string n) => ToInt(Prop(a, n), n);

    /// <summary>数値を整数に丸める。数でない・int の範囲外（非数・無限大を含む）は例外。</summary>
    private static int ToInt(JsonElement v, string n)
    {
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out double d))
            throw new ArgumentException("整数で指定してください: " + n);
        double r = Math.Round(d);
        if (!(r >= int.MinValue && r <= int.MaxValue))
            throw new ArgumentException("整数で指定してください: " + n);
        return (int)r;
    }

    public static int NonNegInt(JsonElement a, string n)
    {
        int v = Int(a, n);
        if (v < 0) throw new ArgumentException("0 以上を指定してください: " + n);
        return v;
    }

    public static float Float(JsonElement a, string n)
    {
        var p = Prop(a, n);
        if (p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out double d))
            throw new ArgumentException("数で指定してください: " + n);
        float v = (float)d;
        if (!float.IsFinite(v)) throw new ArgumentException("値が大きすぎます: " + n);
        return v;
    }

    public static int Port(JsonElement a, string n)
    {
        int v = Int(a, n);
        if (v is < 0 or > 65535) throw new ArgumentException("OSC のポートは 0〜65535 で指定してください（0 は空いている番号を使う）");
        return v;
    }

    public static int? InRange(int? v, int min, int max, string label)
    {
        if (v is { } x && (x < min || x > max)) throw new ArgumentException($"{label}は {min}〜{max} で指定してください");
        return v;
    }

    /// <summary>クライアント名は OSC アドレスの先頭（/名前/...）になるので、英数字と _ - だけ。空は既定。</summary>
    public static string ClientName(string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !AppSettings.IsValidClientName(name))
            throw new ArgumentException("クライアント名は半角の英数字と _ - だけで、64 文字までにしてください");
        return name;
    }

    public static bool Bool(JsonElement a, string n)
    {
        var p = Prop(a, n);
        return p.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new ArgumentException("true か false で指定してください: " + n),
        };
    }

    /// <summary>文字列。null は空文字。それ以外の型は例外。</summary>
    public static string Str(JsonElement a, string n)
    {
        var p = Prop(a, n);
        return p.ValueKind switch
        {
            JsonValueKind.String => p.GetString() ?? "",
            JsonValueKind.Null => "",
            _ => throw new ArgumentException("文字列で指定してください: " + n),
        };
    }

    /// <summary>省略可能な文字列。無い・null・空文字・文字列以外は null。</summary>
    public static string? OptStr(JsonElement a, string n)
        => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String
            && v.GetString() is { Length: > 0 } s ? s : null;

    /// <summary>省略可能な整数。無い・null は null。数なら <see cref="Int"/> と同じ検査、それ以外は例外。</summary>
    public static int? NullableInt(JsonElement a, string n)
    {
        if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty(n, out var v) || v.ValueKind == JsonValueKind.Null)
            return null;
        return ToInt(v, n);
    }

    /// <summary>文字列の配列。配列でない・要素が文字列でないときは例外。</summary>
    public static IReadOnlyList<string> StrArray(JsonElement a, string n)
    {
        var p = Prop(a, n);
        if (p.ValueKind != JsonValueKind.Array) throw new ArgumentException("配列で指定してください: " + n);
        var list = new List<string>();
        foreach (var x in p.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.String) throw new ArgumentException("文字列の配列で指定してください: " + n);
            list.Add(x.GetString() ?? "");
        }
        return list;
    }

    /// <summary>引数の誤りや操作の失敗など、メッセージを画面に見せてよい例外か。</summary>
    public static bool IsExpected(Exception ex)
        => ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException;

    /// <summary>画面に返すエラー文。想定外の例外は詳細を隠す（詳細はログに書く）。</summary>
    public static string ErrorText(Exception ex)
        => IsExpected(ex) ? ex.Message : "予期しないエラーが起きました（詳しくはログを見てください）";
}
