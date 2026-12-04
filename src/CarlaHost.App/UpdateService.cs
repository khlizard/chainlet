using CarlaHost.Core;
using Velopack;
using Velopack.Sources;

namespace CarlaHost.App;

/// <summary>
/// GitHub Releases から新しい版を探し、裏でダウンロードしておく（Velopack）。
/// 入れる・起動し直すのは、画面でボタンが押されたときだけ。押さずに終了したら、次の起動のときに Velopack が入れる。
/// インストールしていない（開発中のビルドなど）ときは何もしない。
/// </summary>
public sealed class UpdateService
{
    private readonly UpdateManager? _manager;
    private VelopackAsset? _ready;
    private bool _checked;

    /// <summary>ダウンロードを終えた新しい版（無ければ null）。</summary>
    public string? ReadyVersion => _ready?.Version.ToString();

    /// <summary>新しい版のダウンロードを終えたとき（値は版数）。CheckAsync を呼んだスレッドで発火する。</summary>
    public event Action<string>? Ready;

    public UpdateService(string repositoryUrl)
    {
        try
        {
            var manager = new UpdateManager(new GithubSource(repositoryUrl, null, false));
            if (manager.IsInstalled) _manager = manager;
        }
        catch (Exception ex)
        {
            AppLog.Error("更新の確認を準備できませんでした", ex);
        }
    }

    public bool Enabled => _manager is not null;

    /// <summary>新しい版を探してダウンロードする（1 回だけ）。失敗してもログに書くだけ。</summary>
    public async Task CheckAsync()
    {
        if (_manager is null || _checked) return;
        _checked = true;
        try
        {
            if (_manager.UpdatePendingRestart is { } pending)
            {
                SetReady(pending);
                return;
            }
            var info = await _manager.CheckForUpdatesAsync();
            if (info is null)
            {
                AppLog.Info("更新の確認: 新しい版は無い");
                return;
            }
            AppLog.Info("更新の確認: 新しい版 " + info.TargetFullRelease.Version + " をダウンロードする");
            await _manager.DownloadUpdatesAsync(info);
            SetReady(info.TargetFullRelease);
        }
        catch (Exception ex)
        {
            // つながらない・GitHub が応答しないなど。使う上では困らないので画面には出さない
            AppLog.Error("更新の確認に失敗しました", ex);
        }
    }

    private void SetReady(VelopackAsset asset)
    {
        _ready = asset;
        AppLog.Info("更新の準備ができた: " + asset.Version);
        Ready?.Invoke(asset.Version.ToString());
    }

    /// <summary>
    /// このプロセスが終わるのを待って更新を入れ、起動し直すよう Velopack に頼む。呼んだあとは、アプリを普通に終了させる。
    /// 準備のできた版が無ければ false。
    /// </summary>
    public bool ApplyAfterExit()
    {
        if (_manager is null || _ready is null) return false;
        AppLog.Info("更新して起動し直す: " + _ready.Version);
        _manager.WaitExitThenApplyUpdates(_ready, silent: false, restart: true, restartArgs: []);
        return true;
    }
}
