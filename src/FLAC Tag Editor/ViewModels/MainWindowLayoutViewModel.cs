using System;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// メインウィンドウの表示状態（最大化／通常表示）および通常表示時の幅・高さの
/// 状態管理と <c>settings.toml</c> への永続化を担う ViewModel。
/// </summary>
public sealed class MainWindowLayoutViewModel : ViewModelBase, IDisposable
{
    private const int SaveDebounceMilliseconds = 300;
    private const int FlushSaveTimeoutSeconds = 5;
    private const double SizeChangeTolerance = 1.0;

    private readonly IAppSettingsService? _appSettingsService;
    private readonly Action<string>? _reportStatus;
    private readonly object _saveLock = new();

    private Task _saveWorkerTask = Task.CompletedTask;
    private CancellationTokenSource? _delayCts;
    private SynchronizationContext? _lastSyncContext;
    private int _pendingDelayMs;
    private bool _isWorkerRunning;
    private bool _hasPendingSave;
    private bool _isInitialized;
    private bool _disposed;

    public MainWindowLayoutViewModel(
        IAppSettingsService? appSettingsService = null,
        Action<string>? reportStatus = null)
    {
        _appSettingsService = appSettingsService;
        _reportStatus = reportStatus;
    }

    /// <summary>
    /// 通常表示時のウィンドウ幅（DIPs）。
    /// </summary>
    public double NormalWidth { get; private set; } = MainWindowSettings.DefaultWidth;

    /// <summary>
    /// 通常表示時のウィンドウ高さ（DIPs）。
    /// </summary>
    public double NormalHeight { get; private set; } = MainWindowSettings.DefaultHeight;

    /// <summary>
    /// ウィンドウが最大化状態かどうか（初回既定値：<c>true</c>）。
    /// </summary>
    public bool IsMaximized { get; private set; } = MainWindowSettings.DefaultIsMaximized;

    /// <summary>
    /// 起動時の設定ロードが完了したかどうか。
    /// </summary>
    public bool IsInitialized => _isInitialized;

    /// <summary>
    /// View 側のウィンドウへ最新状態・サイズを適用するよう要求するイベント。
    /// </summary>
    public event EventHandler? PlacementRequested;

    /// <summary>
    /// 起動時に設定ファイルを読み込み、ウィンドウ状態・通常サイズへ反映する。
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        if (_appSettingsService is null)
        {
            _isInitialized = true;
            PlacementRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        try
        {
            var loadResult = await _appSettingsService.LoadAsync(cancellationToken);
            if (_disposed)
            {
                return;
            }

            if (!loadResult.HasLoadError && loadResult.IsLoadedFromFile)
            {
                ApplySettings(loadResult.Settings);
            }
            else
            {
                ApplyDefaultState();
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            // エラー通知は TrackGridColumnSettingsViewModel 側で行われるため既定値を維持
            ApplyDefaultState();
        }
        finally
        {
            if (!_disposed)
            {
                _isInitialized = true;
            }
        }

        if (!_disposed)
        {
            PlacementRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// 読み込まれた <see cref="AppSettings"/> からメインウィンドウ設定を反映する。
    /// </summary>
    public void ApplySettings(AppSettings? settings)
    {
        if (_disposed)
        {
            return;
        }

        var mainWindow = settings?.MainWindow;
        if (mainWindow is null)
        {
            ApplyDefaultState();
            return;
        }

        NormalWidth = MainWindowSettings.ClampWidth(mainWindow.Width);
        NormalHeight = MainWindowSettings.ClampHeight(mainWindow.Height);
        IsMaximized = mainWindow.IsMaximized;
    }

    /// <summary>
    /// ウィンドウの現在状態（最大化／通常表示）およびサイズを同期し、変更があれば保存を予約する。
    /// 最大化中はモニタサイズで通常表示時の幅・高さを上書きしない。
    /// </summary>
    public void UpdateFromWindow(double width, double height, bool isMaximized, bool immediate = false)
    {
        if (_disposed)
        {
            return;
        }

        // 起動時の設定ロード完了前に発生したウィンドウイベントによる上書きを防止
        if (_appSettingsService is not null && !_isInitialized)
        {
            return;
        }

        var hasChanges = false;

        if (IsMaximized != isMaximized)
        {
            IsMaximized = isMaximized;
            hasChanges = true;
        }

        if (!isMaximized && double.IsFinite(width) && double.IsFinite(height) && width > 0 && height > 0)
        {
            var clampedWidth = MainWindowSettings.ClampWidth(width);
            var clampedHeight = MainWindowSettings.ClampHeight(height);

            if (Math.Abs(NormalWidth - clampedWidth) >= SizeChangeTolerance)
            {
                NormalWidth = clampedWidth;
                hasChanges = true;
            }

            if (Math.Abs(NormalHeight - clampedHeight) >= SizeChangeTolerance)
            {
                NormalHeight = clampedHeight;
                hasChanges = true;
            }
        }

        if (hasChanges)
        {
            ScheduleSave(immediate);
        }
    }

    /// <summary>
    /// 現在の状態から永続化用の <see cref="MainWindowSettings"/> スナップショットを生成する。
    /// </summary>
    public MainWindowSettings BuildMainWindowSettingsSnapshot()
    {
        return new MainWindowSettings
        {
            Width = MainWindowSettings.ClampWidth(NormalWidth),
            Height = MainWindowSettings.ClampHeight(NormalHeight),
            IsMaximized = IsMaximized
        };
    }

    /// <summary>
    /// アプリケーション終了前に、デバウンス待ちの未保存設定を同期的にフラッシュする。
    /// </summary>
    public void FlushPendingSaveSync()
    {
        if (_appSettingsService is null)
        {
            return;
        }

        Task workerTask;
        lock (_saveLock)
        {
            if (_hasPendingSave)
            {
                _pendingDelayMs = 0;
                _delayCts?.Cancel();
                if (!_isWorkerRunning)
                {
                    _isWorkerRunning = true;
                    _saveWorkerTask = RunSaveWorkerAsync();
                }
            }

            workerTask = _saveWorkerTask;
        }

        try
        {
            if (!workerTask.IsCompleted)
            {
                workerTask.Wait(TimeSpan.FromSeconds(FlushSaveTimeoutSeconds));
            }
        }
        catch
        {
            // 終了時の設定保存失敗でアプリ終了を妨げない
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushPendingSaveSync();
        _disposed = true;
    }

    private void ApplyDefaultState()
    {
        NormalWidth = MainWindowSettings.DefaultWidth;
        NormalHeight = MainWindowSettings.DefaultHeight;
        IsMaximized = MainWindowSettings.DefaultIsMaximized;
    }

    private void ScheduleSave(bool immediate)
    {
        if (_disposed || _appSettingsService is null)
        {
            return;
        }

        lock (_saveLock)
        {
            _hasPendingSave = true;
            _pendingDelayMs = immediate ? 0 : SaveDebounceMilliseconds;
            _lastSyncContext = SynchronizationContext.Current;
            _delayCts?.Cancel();

            if (!_isWorkerRunning)
            {
                _isWorkerRunning = true;
                _saveWorkerTask = RunSaveWorkerAsync();
            }
        }
    }

    private async Task RunSaveWorkerAsync()
    {
        while (true)
        {
            int delayMs;
            CancellationTokenSource? delayCts = null;
            SynchronizationContext? syncContext;

            lock (_saveLock)
            {
                if (!_hasPendingSave)
                {
                    _isWorkerRunning = false;
                    _delayCts?.Dispose();
                    _delayCts = null;
                    return;
                }

                delayMs = _pendingDelayMs;
                syncContext = _lastSyncContext;

                if (delayMs > 0)
                {
                    _delayCts?.Dispose();
                    delayCts = new CancellationTokenSource();
                    _delayCts = delayCts;
                }
                else
                {
                    _hasPendingSave = false;
                }
            }

            if (delayCts is not null)
            {
                try
                {
                    await Task.Delay(delayMs, delayCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    continue;
                }

                lock (_saveLock)
                {
                    if (!_hasPendingSave)
                    {
                        continue;
                    }

                    _hasPendingSave = false;
                }
            }

            if (_appSettingsService is null)
            {
                continue;
            }

            try
            {
                var snapshot = BuildMainWindowSettingsSnapshot();
                await _appSettingsService
                    .UpdateAsync(settings => settings.MainWindow = snapshot, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    var errorMessage = $"設定ファイルの保存に失敗しました: {ex.Message}";
                    if (syncContext is not null)
                    {
                        syncContext.Post(_ => _reportStatus?.Invoke(errorMessage), null);
                    }
                    else
                    {
                        _reportStatus?.Invoke(errorMessage);
                    }
                }
            }
        }
    }
}
