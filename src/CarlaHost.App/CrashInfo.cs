using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using CarlaHost.Core;

namespace CarlaHost.App;

/// <summary>Windows のアプリケーションログから、Chainlet が落ちたときの記録（Application Error、イベント ID 1000）を探す。</summary>
internal static class CrashInfo
{
    /// <summary>Windows や .NET 自体のモジュール。ここで落ちていても、原因は別の場所のことが多いので画面には出さない。</summary>
    private static readonly HashSet<string> GenericModules = new(StringComparer.OrdinalIgnoreCase)
    {
        "ntdll.dll", "KERNELBASE.dll", "kernel32.dll", "coreclr.dll", "clrjit.dll", "ucrtbase.dll", "msvcrt.dll", "unknown",
    };

    public sealed record Crash(string Module, string Code)
    {
        public bool IsGeneric => GenericModules.Contains(Module);
        public override string ToString() => $"{Module}（例外コード 0x{Code}）"; // ログ用

        /// <summary>画面に出す説明（今の言語）。</summary>
        public string Describe() => Strings.T("recover.crashModule", ("module", Module), ("code", Code));
    }

    /// <summary>プロセス pid の Chainlet.exe が sinceUtc 以降に落ちた記録。見つからない・読めないときは null。</summary>
    public static Crash? Find(int pid, DateTime sinceUtc)
    {
        try
        {
            string since = sinceUtc.AddSeconds(-5).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = $"*[System[Provider[@Name='Application Error'] and (EventID=1000) and TimeCreated[@SystemTime>='{since}']]]";
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query));
            for (var e = reader.ReadEvent(); e is not null; e = reader.ReadEvent())
            {
                using (e)
                {
                    // 0: アプリ名, 3: モジュール名, 6: 例外コード, 8: プロセス ID（16 進）
                    var p = e.Properties;
                    if (p.Count < 9) continue;
                    if (!string.Equals(p[0].Value as string, "Chainlet.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (ParsePid(p[8].Value) != pid) continue;
                    string code = (p[6].Value?.ToString() ?? "").Replace("0x", "", StringComparison.OrdinalIgnoreCase);
                    return new Crash(p[3].Value?.ToString() ?? "unknown", code);
                }
            }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        return null;
    }

    private static int ParsePid(object? value)
    {
        string s = value?.ToString() ?? "";
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex) ? hex : -1;
        return int.TryParse(s, out int dec) ? dec : -1;
    }
}
