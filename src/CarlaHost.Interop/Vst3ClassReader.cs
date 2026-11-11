using System.Runtime.InteropServices;
using System.Text;

namespace CarlaHost.Interop;

/// <summary>VST3 ファイル内の 1 クラス（プラグイン）。ClassId は Carla の tuid2str と同じ書式。</summary>
public sealed record Vst3ClassInfo(string Name, string ClassId, string Vendor);

/// <summary>
/// VST3 ファイルを読み込み、IPluginFactory からオーディオクラスの一覧を取得する。
/// プラグインをロードするため、使い捨てのプロセスから呼ぶこと（アンロードしない）。
/// </summary>
public static unsafe class Vst3ClassReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PFactoryInfo
    {
        public fixed byte Vendor[64];
        public fixed byte Url[256];
        public fixed byte Email[128];
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PClassInfo
    {
        public fixed byte Cid[16];
        public int Cardinality;
        public fixed byte Category[32];
        public fixed byte Name[64];
    }

    public static IReadOnlyList<Vst3ClassInfo> Read(string vst3Path)
    {
        string binary = Directory.Exists(vst3Path)
            ? Path.Combine(vst3Path, "Contents", "x86_64-win", Path.GetFileNameWithoutExtension(vst3Path) + ".vst3")
            : vst3Path;
        if (!File.Exists(binary)) throw new FileNotFoundException("VST3 ファイルが見つかりません: " + binary, binary);

        nint lib = NativeLibrary.Load(binary);
        if (NativeLibrary.TryGetExport(lib, "InitDll", out var init))
            ((delegate* unmanaged<byte>)init)();
        if (!NativeLibrary.TryGetExport(lib, "GetPluginFactory", out var getFactory))
            throw new InvalidOperationException("Not a VST3 plugin");
        nint factory = ((delegate* unmanaged<nint>)getFactory)();
        if (factory == 0) throw new InvalidOperationException("Not a VST3 plugin");

        try
        {
            nint* vtbl = *(nint**)factory;
            var release = (delegate* unmanaged<nint, int>)vtbl[2];
            var getFactoryInfo = (delegate* unmanaged<nint, PFactoryInfo*, int>)vtbl[3];
            var countClasses = (delegate* unmanaged<nint, int>)vtbl[4];
            var getClassInfo = (delegate* unmanaged<nint, int, PClassInfo*, int>)vtbl[5];

            try
            {
                string vendor = "";
                PFactoryInfo fi = default;
                if (getFactoryInfo(factory, &fi) == 0) vendor = Utf8(fi.Vendor, 64).Trim();

                var list = new List<Vst3ClassInfo>();
                int n = countClasses(factory);
                for (int i = 0; i < n; i++)
                {
                    PClassInfo ci = default;
                    if (getClassInfo(factory, i, &ci) != 0) continue;
                    if (Utf8(ci.Category, 32) != "Audio Module Class") continue;
                    list.Add(new Vst3ClassInfo(Utf8(ci.Name, 64), FormatClassId(new ReadOnlySpan<byte>(ci.Cid, 16)), vendor));
                }
                return list;
            }
            finally
            {
                release(factory);
            }
        }
        finally
        {
            // ExitDll / NativeLibrary.Free は呼ばない（使い捨てプロセス前提。アンロードでクラッシュするプラグインがある）
        }
    }

    private static string Utf8(byte* p, int max)
    {
        int len = 0;
        while (len < max && p[len] != 0) len++;
        return Encoding.UTF8.GetString(p, len);
    }

    /// <summary>Carla の tuid2str と同じ書式（0x%08X,0x%08X,0x%08X,0x%08X）。</summary>
    public static string FormatClassId(ReadOnlySpan<byte> cid)
    {
        if (cid.Length < 16) throw new ArgumentException("クラス ID は 16 バイトです。", nameof(cid));
        var sb = new StringBuilder(43);
        for (int g = 0; g < 4; g++)
        {
            uint v = (uint)(cid[g * 4] << 24 | cid[g * 4 + 1] << 16 | cid[g * 4 + 2] << 8 | cid[g * 4 + 3]);
            if (g > 0) sb.Append(',');
            sb.Append("0x").Append(v.ToString("X8"));
        }
        return sb.ToString();
    }
}
