using System;
using System.Threading;
using System.Threading.Tasks;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// 設定・定義カタログの非同期保存におけるデバウンス待機・最新スナップショット合流・
/// 終了時同期フラッシュ・UI スレッドへのエラー通知を一元管理するコーディネータ。
/// </summary>
/// <typeparam name="TSnapshot">呼び出し元スレッドで構築される不変または独立した保存用スナップショット型。</typeparam>
internal sealed class AsyncSaveCoordinator<TSnapshot> : IDisposable
{
    public const string DefaultSettingsSaveErrorPrefix = "設定ファイルの保存に失敗しました";
    private const int DefaultFlushTimeoutSeconds = 5;

    private readonly Func<TSnapshot, CancellationToken, Task>? _persistAsync;
    private readonly int _debounceMilliseconds;
    private readonly Action<string>? _reportStatus;
    private readonly string _errorMessagePrefix;
    private readonly int _flushTimeoutSeconds;
    private readonly object _saveLock = new();

    private Task _saveWorkerTask = Task.CompletedTask;
    private CancellationTokenSource? _delayCts;
    private SynchronizationContext? _lastSyncContext;
    private TSnapshot? _latestSnapshot;
    private int _pendingDelayMs;
    private bool _isWorkerRunning;
    private bool _hasPendingSave;
    private bool _disposed;

    public AsyncSaveCoordinator(
        Func<TSnapshot, CancellationToken, Task>? persistAsync,
        int debounceMilliseconds = 0,
        Action<string>? reportStatus = null,
        string errorMessagePrefix = DefaultSettingsSaveErrorPrefix,
        int flushTimeoutSeconds = DefaultFlushTimeoutSeconds)
    {
        _persistAsync = persistAsync;
        _debounceMilliseconds = Math.Max(0, debounceMilliseconds);
        _reportStatus = reportStatus;
        _errorMessagePrefix = errorMessagePrefix;
        _flushTimeoutSeconds = Math.Max(1, flushTimeoutSeconds);
    }

    /// <summary>
    /// 最新スナップショットの保存を予約する。デバウンス待機中の古い予約は最新スナップショットへ合流する。
    /// </summary>
    public void Schedule(TSnapshot snapshot, bool immediate = false)
    {
        if (_persistAsync is null)
        {
            return;
        }

        lock (_saveLock)
        {
            if (_disposed)
            {
                return;
            }

            _latestSnapshot = snapshot;
            _hasPendingSave = true;
            _pendingDelayMs = immediate ? 0 : _debounceMilliseconds;
            _lastSyncContext = SynchronizationContext.Current;
            _delayCts?.Cancel();

            if (!_isWorkerRunning)
            {
                _isWorkerRunning = true;
                _saveWorkerTask = RunSaveWorkerAsync();
            }
        }
    }

    /// <summary>
    /// デバウンス待機を即座に解除し、進行中または保留中の保存完了をタイムアウト付きで同期待機する。
    /// </summary>
    public void FlushSync()
    {
        if (_persistAsync is null)
        {
            return;
        }

        Task workerTask;
        lock (_saveLock)
        {
            if (_disposed)
            {
                return;
            }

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
                workerTask.Wait(TimeSpan.FromSeconds(_flushTimeoutSeconds));
            }
        }
        catch
        {
            // 終了時の設定保存失敗やタイムアウトでアプリ終了を妨げない
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        FlushSync();

        lock (_saveLock)
        {
            _disposed = true;
            _hasPendingSave = false;
            _latestSnapshot = default;
            _delayCts?.Cancel();
            _delayCts?.Dispose();
            _delayCts = null;
        }
    }

    private async Task RunSaveWorkerAsync()
    {
        while (true)
        {
            int delayMs;
            CancellationTokenSource? delayCts = null;
            SynchronizationContext? syncContext;
            TSnapshot snapshot = default!;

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
                    snapshot = _latestSnapshot!;
                    _latestSnapshot = default;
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

                    snapshot = _latestSnapshot!;
                    _latestSnapshot = default;
                    _hasPendingSave = false;
                }
            }

            if (_persistAsync is null)
            {
                continue;
            }

            try
            {
                await _persistAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                bool isDisposed;
                lock (_saveLock)
                {
                    isDisposed = _disposed;
                }

                if (!isDisposed && _reportStatus is not null)
                {
                    var errorMessage = $"{_errorMessagePrefix}: {ex.Message}";
                    if (syncContext is not null)
                    {
                        syncContext.Post(_ =>
                        {
                            if (!_disposed)
                            {
                                _reportStatus.Invoke(errorMessage);
                            }
                        }, null);
                    }
                    else
                    {
                        _reportStatus.Invoke(errorMessage);
                    }
                }
            }
        }
    }
}
