using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CarlaHost.Core;

namespace CarlaHost.App;

/// <summary>
/// 読み込み（エンジンの起動、プロジェクトの読み込み、プラグインの追加、デバイスの調査）を見張る。
/// <list type="bullet">
/// <item>段階が進むたびに loading.json へ書く。プラグインやドライバが落ちると同じプロセスでは捕まえられないので、次の起動でこれを見て立て直す。</item>
/// <item>同じ段階のまま <see cref="HangAfter"/> 経ったら、別スレッドからダイアログを出す（画面スレッドは止まっている）。
/// 「終了して起動し直す」を選ぶと、選んだ内容を記録に書き、新しい Chainlet を起動してから自分を終了する。</item>
/// </list>
/// </summary>
public sealed class LoadGuard : IDisposable
{
    /// <summary>この時間、同じ段階のままなら固まったとみなす。環境変数 CHAINLET_HANG_SECONDS で変えられる（動作確認用）。</summary>
    public static readonly TimeSpan HangAfter = TimeSpan.FromSeconds(
        int.TryParse(Environment.GetEnvironmentVariable("CHAINLET_HANG_SECONDS"), out int s) && s is >= 1 and <= 3600 ? s : 30);
    public static string RecordPath => Path.Combine(AppPaths.Local, "loading.json");

    private readonly object _lock = new();
    private readonly Thread _watcher;
    private LoadRecord? _current;
    private int _depth;
    private int _step;           // 段階が変わるたびに増える
    private long _stepTick;      // 今の段階に入った時刻（Environment.TickCount64）
    private int _promptedStep = -1;
    private ChoiceDialog? _dialog;
    private int _dialogStep = -1;
    private volatile bool _disposed;

    public LoadGuard()
    {
        _watcher = new Thread(Watch) { IsBackground = true, Name = "Chainlet.LoadGuard" };
        _watcher.Start();
    }

    /// <summary>見張りを始める。入れ子にした場合は外側が終わるまで続く（内側の operation は使わない）。</summary>
    public Scope Begin(string operation, string? project = null)
    {
        LoadRecord? record = null;
        lock (_lock)
        {
            if (_depth++ == 0)
            {
                _current = record = new LoadRecord
                {
                    Pid = Environment.ProcessId,
                    StartedUtc = DateTime.UtcNow,
                    Operation = operation,
                    Project = project,
                };
                NextStep();
            }
        }
        if (record is not null) LoadRecordStore.Write(RecordPath, record);
        return new Scope(this);
    }

    public readonly struct Scope(LoadGuard guard) : IDisposable
    {
        public void Dispose() => guard.End();
    }

    private void End()
    {
        lock (_lock)
        {
            if (_depth == 0 || --_depth > 0) return;
            _current = null;
            NextStep();
        }
        LoadRecordStore.Delete(RecordPath);
    }

    /// <summary>オーディオデバイスを開く（調べる）段階に入る。</summary>
    public void Engine(string driver, string? device) =>
        Update(r => r with { Stage = LoadRecord.StageEngine, Driver = driver, Device = device, PluginIndex = -1, PluginName = null });

    /// <summary>プラグインを読み込む段階に入る。index はプロジェクト内の番号（プロジェクト外は -1）。</summary>
    public void Plugin(int index, string? name) =>
        Update(r => r with { Stage = LoadRecord.StagePlugin, PluginIndex = index, PluginName = name });

    private void Update(Func<LoadRecord, LoadRecord> change)
    {
        LoadRecord record;
        lock (_lock)
        {
            if (_current is null) return;
            _current = record = change(_current);
            NextStep();
        }
        LoadRecordStore.Write(RecordPath, record);
    }

    private void NextStep()
    {
        _step++;
        _stepTick = Environment.TickCount64;
    }

    // ---- 固まったときのダイアログ -------------------------------------------------

    private void Watch()
    {
        while (!_disposed)
        {
            Thread.Sleep(500);
            LoadRecord? record;
            int step;
            long tick;
            ChoiceDialog? open;
            lock (_lock)
            {
                record = _current;
                step = _step;
                tick = _stepTick;
                open = _dialog;
                // 読み込みが進んだら、出ているダイアログは閉じる
                if (open is not null && _dialogStep != step)
                {
                    open.Dispatcher.BeginInvoke(open.Close);
                    _dialog = null;
                    open = null;
                }
            }
            if (open is not null || record is null || record.Stage == "") continue;
            if (step == _promptedStep) continue;
            if (Environment.TickCount64 - tick < HangAfter.TotalMilliseconds) continue;
            _promptedStep = step;
            ShowHangDialog(record, step);
        }
    }

    private sealed record Choice(string Label, string? Decision);

    private void ShowHangDialog(LoadRecord record, int step)
    {
        var (message, choices) = Describe(record);
        AppLog.Info($"読み込みが {HangAfter.TotalSeconds:0} 秒以上終わらない: {Summary(record)}");
        var thread = new Thread(() =>
        {
            try { RunHangDialog(message, choices, step); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } // 早く抜けたときも、このスレッドの Dispatcher を止める
        })
        { IsBackground = true, Name = "Chainlet.HangDialog" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void RunHangDialog(string message, List<Choice> choices, int step)
    {
        var dlg = new ChoiceDialog(message, null, choices.Select(c => c.Label).ToList()) { Topmost = true };
        lock (_lock)
        {
            if (_step != step) return; // 出す前に進んだ
            _dialog = dlg;
            _dialogStep = step;
        }
        dlg.ShowDialog();
        lock (_lock)
        {
            if (_dialog == dlg) _dialog = null;
        }
        string? decision = dlg.Result >= 0 ? choices[dlg.Result].Decision : null;
        if (decision is not null)
        {
            RestartWith(decision);
        }
        else
        {
            // 「待つ」：さらに同じだけ待ってから、もう一度聞く
            lock (_lock)
            {
                if (_step == step)
                {
                    _stepTick = Environment.TickCount64;
                    _promptedStep = -1;
                }
            }
            if (dlg.Result >= 0) AppLog.Info("読み込みを待つ");
        }
    }

    private static (string Message, List<Choice> Choices) Describe(LoadRecord r)
    {
        var wait = new Choice(Strings.T("hang.wait"), null);
        long seconds = (long)HangAfter.TotalSeconds;
        if (r.Stage == LoadRecord.StageEngine)
        {
            string device = DeviceLabel(r);
            if (r.Operation == LoadRecord.ProbeDevice)
                return (Strings.N("hang.probe", seconds, ("device", device)),
                    [wait, new(Strings.T("hang.restart"), LoadRecord.Restart)]);
            return (Strings.N("hang.open", seconds, ("device", device)),
                [wait, new(Strings.T("hang.restartNoEngine"), LoadRecord.NoEngine)]);
        }
        string plugin = PluginLabel(r);
        string message = Strings.N("hang.plugin", seconds, ("plugin", plugin));
        if (r.Operation == LoadRecord.AddPlugin || r.Project is null)
            return (message, [wait, new(Strings.T("hang.restart"), LoadRecord.Restart)]);
        return (message,
            [wait,
             new(Strings.T("hang.restartSkipPlugin"), LoadRecord.SkipPlugin),
             new(Strings.T("hang.restartNoProject"), LoadRecord.NoProject)]);
    }

    internal static string PluginLabel(LoadRecord r) =>
        r.PluginIndex >= 0
            ? Strings.T("recover.pluginAt", ("name", r.PluginName), ("index", r.PluginIndex))
            : Strings.T("recover.plugin", ("name", r.PluginName));

    internal static string DeviceLabel(LoadRecord r) =>
        Strings.T("recover.device", ("device", r.Device), ("driver", r.Driver));

    internal static string Summary(LoadRecord r) =>
        $"{r.Operation} / {(r.Stage == "" ? "-" : r.Stage)} / {r.Driver} {r.Device} / {r.Project} / #{r.PluginIndex} {r.PluginName}";

    /// <summary>選んだ内容を記録に書き、新しい Chainlet を起動してから自分を終了する。</summary>
    private void RestartWith(string decision)
    {
        LoadRecord? record;
        lock (_lock) record = _current;
        if (record is null) return; // 押す前に読み込みが終わった
        LoadRecordStore.Write(RecordPath, record with { Decision = decision });
        AppLog.Info($"応答がないため終了して起動し直す（{decision}）: {Summary(record)}");
        try
        {
            // ChildProcessJob には入れない（入れると、この後の Kill で新しい Chainlet も止まる）
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--after {Environment.ProcessId}") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            AppLog.Error("起動し直せませんでした", ex);
        }
        Process.GetCurrentProcess().Kill();
    }

    public void Dispose()
    {
        _disposed = true;
        ChoiceDialog? open;
        lock (_lock) { open = _dialog; _dialog = null; }
        open?.Dispatcher.BeginInvoke(open.Close);
    }
}
