using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace CarlaHost.App;

/// <summary>
/// 一定間隔で UI スレッドの tick を呼ぶ。
/// DispatcherTimer は Win32 のタイマーの細かさのため、20 ms を指定しても約 31 ms ごとになる。
/// OSC はこの間隔でしか受け取らない（carla_engine_idle の中）ので、高分解能の待機タイマーで刻む。
/// <para>
/// 待機は別スレッドで行い、tick は dispatcher に投げる。UI スレッドが忙しいあいだは tick を溜めない（DispatcherTimer と同じ）。
/// Stop / Dispose のあとは tick を呼ばない。
/// </para>
/// </summary>
internal sealed class HighResolutionTicker : IDisposable
{
    private const uint CreateWaitableTimerHighResolution = 0x2;
    private const uint TimerAllAccess = 0x1F0003;
    private const uint Infinite = 0xFFFFFFFF;

    private readonly Dispatcher _dispatcher;
    private readonly TimeSpan _interval;
    private readonly Action _tick;
    private readonly object _gate = new();
    private nint _timer;
    private nint _stopEvent;
    private Thread? _thread;
    private int _pending;
    private volatile bool _started;
    private bool _disposed;

    public HighResolutionTicker(Dispatcher dispatcher, TimeSpan interval, Action tick)
    {
        _dispatcher = dispatcher;
        _interval = interval;
        _tick = tick;
    }

    /// <summary>刻み始める。すでに動いていれば何もしない。</summary>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread != null) return;

            nint timer = CreateWaitableTimerExW(0, null, CreateWaitableTimerHighResolution, TimerAllAccess);
            if (timer == 0) timer = CreateWaitableTimerExW(0, null, 0, TimerAllAccess); // 古い Windows：細かさは落ちる
            if (timer == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            nint stop = CreateEventW(0, true, false, null);
            if (stop == 0)
            {
                int err = Marshal.GetLastWin32Error();
                CloseHandle(timer);
                throw new Win32Exception(err);
            }

            _timer = timer;
            _stopEvent = stop;
            _started = true;
            _pending = 0;
            _thread = new Thread(() => Run(timer, stop))
            {
                IsBackground = true,
                Name = "Chainlet ticker",
                Priority = ThreadPriority.AboveNormal,
            };
            _thread.Start();
        }
    }

    /// <summary>止める。スレッドの終了を待つ。Stop のあとは tick が呼ばれない。</summary>
    public void Stop()
    {
        Thread? thread;
        nint timer, stop;
        lock (_gate)
        {
            thread = _thread;
            if (thread == null) return;
            timer = _timer;
            stop = _stopEvent;
            _started = false;
            _thread = null;
            _timer = 0;
            _stopEvent = 0;
            SetEvent(stop);
        }
        // スレッドは dispatcher を待たない（BeginInvoke は非同期）ので、UI スレッドから呼んでも詰まらない
        thread.Join();
        CloseHandle(timer);
        CloseHandle(stop);
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop();
    }

    private void Run(nint timer, nint stop)
    {
        nint[] handles = [stop, timer];
        long due = -_interval.Ticks; // 負の値は相対時間（100 ns 単位）
        while (_started)
        {
            if (!SetWaitableTimer(timer, ref due, 0, 0, 0, false)) break;
            uint r = WaitForMultipleObjects(2, handles, false, Infinite);
            if (r != 1) break; // 0: 停止要求、それ以外: 失敗
            if (Interlocked.Exchange(ref _pending, 1) != 0) continue;
            try { _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(OnDispatch)); }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException) { break; }
        }
    }

    private void OnDispatch()
    {
        Volatile.Write(ref _pending, 0);
        if (_started) _tick();
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int period, nint completionRoutine, nint arg, [MarshalAs(UnmanagedType.Bool)] bool resume);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateEventW(nint attributes, [MarshalAs(UnmanagedType.Bool)] bool manualReset, [MarshalAs(UnmanagedType.Bool)] bool initialState, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetEvent(nint handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForMultipleObjects(uint count, nint[] handles, [MarshalAs(UnmanagedType.Bool)] bool waitAll, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
