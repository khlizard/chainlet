using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CarlaHost.Core;

namespace CarlaHost.App;

/// <summary>
/// 子プロセスを、Chainlet が終わると一緒に止まる Job Object に入れる（JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE）。
/// ジョブのハンドルはプロセスが終わるまで閉じない。落ちた・Kill された場合も OS がハンドルを閉じるので、子も止まる。
/// <para>
/// VST3 のスキャン（--scan-vst3）だけに使う。固まったプラグインを読んだ子が残ると、インストール先の exe をつかんで更新やアンインストールを妨げる。
/// LoadGuard が起動し直す新しい Chainlet は入れないこと（自分を Kill した瞬間に、新しい方も止まる）。
/// </para>
/// </summary>
internal static class ChildProcessJob
{
    private static readonly Lazy<nint> Job = new(Create);

    /// <summary>p をジョブに入れる。失敗しても例外は出さない（ログだけ）。</summary>
    public static void Assign(Process p)
    {
        nint job = Job.Value;
        if (job == 0) return;
        try
        {
            if (!AssignProcessToJobObject(job, p.Handle))
                AppLog.Error("子プロセスをジョブに入れられませんでした", new Win32Exception(Marshal.GetLastWin32Error()));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // もう終わっている
        }
    }

    private static nint Create()
    {
        nint job = CreateJobObjectW(0, null);
        if (job == 0)
        {
            AppLog.Error("ジョブを作れませんでした", new Win32Exception(Marshal.GetLastWin32Error()));
            return 0;
        }
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            AppLog.Error("ジョブを設定できませんでした", new Win32Exception(Marshal.GetLastWin32Error()));
            CloseHandle(job);
            return 0;
        }
        return job;
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateJobObjectW(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(nint job, int infoClass, ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
