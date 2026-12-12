using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

public sealed partial class FlacConversionDialogViewModel
{
    private const double CompletedProgressPercent = 100.0;

    /// <summary>
    /// <c>settings.toml</c> から変換オプションおよび FFmpeg パスを読み込み、FFmpeg の検証を開始する。
    /// 「元ファイルを削除する」は安全のため常に OFF (<c>false</c>) へ初期化される。
    /// </summary>
    public async Task LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        if (_appSettingsService is not null && !_disposed)
        {
            try
            {
                var loadResult = await _appSettingsService.LoadAsync(cancellationToken);
                ApplyLoadedSettings(loadResult.Settings);
            }
            catch
            {
                // 設定読み込みエラー時は既定値のまま続行
            }
        }

        // 誤削除防止のため起動・オープン時は常に OFF
        DeleteSourceAfterConversion = false;
        RefreshPlannedOutputs();
        UpdateIdleStatusForCurrentState();

        _ = ValidateFfmpegInternalAsync(savePathToSettings: false);
    }

    /// <summary>
    /// ダイアログ終了時にメイン画面へ返す結果モデルを構築する。
    /// 一度も変換が実行されていない場合は <c>null</c> を返す。
    /// </summary>
    public FlacConversionDialogResult? BuildDialogResult()
    {
        if (!_hasExecutedBatch && _sessionConvertedPaths.Count == 0)
        {
            return null;
        }

        var pathsToAppend = AutoAppendToTrackList
            ? _sessionConvertedPaths.ToList()
            : [];

        return new FlacConversionDialogResult(
            ConvertedFlacPathsToAppend: pathsToAppend,
            TotalConvertedCount: _sessionConvertedCount,
            TotalSkippedCount: _sessionSkippedCount,
            TotalFailedCount: _sessionFailedCount,
            TotalDeletedSourceCount: _sessionDeletedSourceCount,
            AutoAppendEnabled: AutoAppendToTrackList);
    }

    public async Task<bool> ConfirmCloseAsync()
    {
        if (IsConverting)
        {
            CancelConversion();
            var runningTask = _runningConversionTask;
            if (runningTask is not null)
            {
                try
                {
                    await runningTask;
                }
                catch
                {
                    // キャンセル終了例外は無視
                }
            }
        }

        _settingsSaveCoordinator.FlushSync();
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanBrowseOrValidateFfmpeg))]
    private async Task BrowseFfmpegAsync()
    {
        if (_fileDialogService is null)
        {
            return;
        }

        var selectedPath = await _fileDialogService.OpenFfmpegExecutableAsync(BrowseFfmpegDialogTitle);
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        FfmpegPath = selectedPath;
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanClearFfmpegPath))]
    private async Task ClearFfmpegPathAsync()
    {
        FfmpegPath = string.Empty;
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanBrowseOrValidateFfmpeg))]
    private async Task ValidateFfmpegAsync()
    {
        await ValidateFfmpegInternalAsync(savePathToSettings: true);
    }

    [RelayCommand(CanExecute = nameof(CanStartConversion))]
    private async Task StartConversionAsync()
    {
        if (_conversionService is null || IsConverting)
        {
            return;
        }

        if (HasCustomOutputDirectoryError)
        {
            CurrentStatusText = MissingCustomOutputDirStatusText;
            return;
        }

        var options = BuildConversionOptions();
        var distinctRootCount = FlacConversionRules.CountDistinctSourceRoots(Items.Select(i => i.Item));

        var pendingOrRetryableRows = Items
            .Where(i => i.Status != FlacConversionItemStatus.Converted)
            .ToArray();

        if (pendingOrRetryableRows.Length == 0)
        {
            pendingOrRetryableRows = Items
                .Where(i => !i.IsSourceDeleted)
                .ToArray();
        }

        if (pendingOrRetryableRows.Length == 0)
        {
            CurrentStatusText = "変換可能な対象ファイルがありません";
            return;
        }

        foreach (var row in pendingOrRetryableRows)
        {
            row.ResetForRetry(options, distinctRootCount);
        }

        _settingsSaveCoordinator.Schedule(BuildSettingsSnapshot(), immediate: true);

        _conversionCts?.Cancel();
        _conversionCts?.Dispose();
        _conversionCts = new CancellationTokenSource();
        var cancellationToken = _conversionCts.Token;

        _activeBatchRows = pendingOrRetryableRows;
        ProgressPercent = 0;
        ProgressCountText = string.Empty;
        IsConverting = true;
        CurrentStatusText = "FFmpeg を確認中...";

        var task = RunConversionCoreAsync(pendingOrRetryableRows, options, cancellationToken);
        _runningConversionTask = task;

        try
        {
            await task;
        }
        finally
        {
            if (ReferenceEquals(_runningConversionTask, task))
            {
                _runningConversionTask = null;
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelConversion))]
    private void CancelConversion()
    {
        if (!IsConverting)
        {
            return;
        }

        CurrentStatusText = "FLAC 変換をキャンセルしています...";
        _conversionCts?.Cancel();
    }

    [RelayCommand]
    private async Task CloseAsync()
    {
        if (IsConverting)
        {
            await ConfirmCloseAsync();
        }
        else
        {
            _settingsSaveCoordinator.FlushSync();
        }

        CloseRequested?.Invoke(BuildDialogResult());
    }

    private async Task RunConversionCoreAsync(
        FlacConversionItemViewModel[] targetRows,
        FlacConversionOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            var progress = new Progress<FlacConversionProgress>(OnProgressReported);
            var inputs = targetRows.Select(r => r.Item).ToList();

            var batchResult = await _conversionService!.ConvertAsync(
                inputs,
                options,
                progress,
                cancellationToken);

            _hasExecutedBatch = true;
            IsFfmpegAvailable = true;

            foreach (var itemResult in batchResult.ItemResults)
            {
                if (itemResult.ItemIndex >= 0 && itemResult.ItemIndex < targetRows.Length)
                {
                    targetRows[itemResult.ItemIndex].ApplyFinalResult(itemResult);
                }

                if (itemResult.HasOutputFlac && _sessionConvertedPathSet.Add(NormalizeFullPath(itemResult.OutputFlacPath!)))
                {
                    _sessionConvertedPaths.Add(itemResult.OutputFlacPath!);
                }
            }

            _sessionConvertedCount += batchResult.ConvertedCount;
            _sessionSkippedCount += batchResult.SkippedCount;
            _sessionFailedCount += batchResult.FailedCount;
            _sessionDeletedSourceCount += batchResult.DeletedSourceCount;

            var resolvedTotalSteps = batchResult.TotalSteps > 0
                ? batchResult.TotalSteps
                : FlacConversionRules.CalculateTotalProgressSteps(inputs.Count, options);
            ProgressPercent = CompletedProgressPercent;
            ProgressCountText = FormatProgressCountText(resolvedTotalSteps, resolvedTotalSteps, CompletedProgressPercent);
            ResultSummaryText = BuildBatchResultSummary(batchResult);
            CurrentStatusText = BuildCompletionStatusText(batchResult);
        }
        catch (OperationCanceledException)
        {
            foreach (var row in targetRows)
            {
                if (row.Status == FlacConversionItemStatus.Converting)
                {
                    row.ApplyLiveProgress(FlacConversionItemStatus.Canceled, null, null);
                }
            }

            CurrentStatusText = "FLAC 変換をキャンセルしました";
            ResultSummaryText = "変換はキャンセルされました";
        }
        catch (Exception ex)
        {
            IsFfmpegAvailable = false;
            FfmpegStatusDetailText = ex.Message;
            CurrentStatusText = $"変換エラー: {ex.Message}";
        }
        finally
        {
            _activeBatchRows = [];
            IsConverting = false;
            StartConversionCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnProgressReported(FlacConversionProgress progress)
    {
        if (_disposed || !IsConverting || progress.Phase == FlacConversionProgressPhase.Completed)
        {
            return;
        }

        ProgressPercent = progress.ProgressPercent;
        ProgressCountText = FormatProgressCountText(progress.CompletedSteps, progress.TotalSteps, progress.ProgressPercent);
        CurrentStatusText = progress.StatusText;

        if (progress.ItemIndex is { } idx
            && idx >= 0
            && idx < _activeBatchRows.Length
            && progress.ItemStatus is { } itemStatus)
        {
            _activeBatchRows[idx].ApplyLiveProgress(
                itemStatus,
                progress.ItemOutputPath,
                progress.ItemDetailMessage);
        }
    }

    private static string FormatProgressCountText(int completedSteps, int totalSteps, double progressPercent) =>
        totalSteps > 0
            ? $"{completedSteps} / {totalSteps} ({progressPercent:0}%)"
            : string.Empty;

    private string BuildCompletionStatusText(FlacConversionBatchResult batchResult)
    {
        if (batchResult.ConvertedCount > 0)
        {
            return AutoAppendToTrackList
                ? $"変換完了（成功 {batchResult.ConvertedCount} 件）—「閉じる」で現在のトラック一覧へ追加されます"
                : $"変換完了（成功 {batchResult.ConvertedCount} 件）";
        }

        if (batchResult.SkippedCount > 0 && batchResult.FailedCount == 0)
        {
            return $"同名の .flac ファイルが既に存在するため {batchResult.SkippedCount} 件すべてスキップされました";
        }

        return $"FLAC 変換に失敗しました（失敗 {batchResult.FailedCount} 件）";
    }

    private static string BuildBatchResultSummary(FlacConversionBatchResult batchResult)
    {
        var parts = new List<string>(4)
        {
            $"成功 {batchResult.ConvertedCount} 件"
        };

        if (batchResult.SkippedCount > 0)
        {
            parts.Add($"スキップ {batchResult.SkippedCount} 件");
        }

        if (batchResult.FailedCount > 0)
        {
            parts.Add($"失敗 {batchResult.FailedCount} 件");
        }

        if (batchResult.DeletedSourceCount > 0)
        {
            parts.Add($"元削除 {batchResult.DeletedSourceCount} 件");
        }

        return $"変換結果: {string.Join(" / ", parts)}";
    }

    private async Task ValidateFfmpegInternalAsync(bool savePathToSettings)
    {
        if (_conversionService is null || _disposed)
        {
            return;
        }

        _validationCts?.Cancel();
        _validationCts?.Dispose();
        _validationCts = new CancellationTokenSource();
        var cancellationToken = _validationCts.Token;

        var targetPath = FfmpegPath.Trim();
        IsValidatingFfmpeg = true;
        FfmpegStatusDetailText = "FFmpeg を確認中...";

        try
        {
            var result = await _conversionService.ValidateFfmpegAsync(targetPath, cancellationToken);
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            IsFfmpegAvailable = result.IsAvailable;
            if (result.IsAvailable)
            {
                var sourceLabel = result.IsAutoDetected ? "自動検出" : "指定パス";
                var versionSuffix = string.IsNullOrWhiteSpace(result.VersionText)
                    ? string.Empty
                    : $" ({result.VersionText})";
                FfmpegStatusDetailText = $"{sourceLabel}: {result.ResolvedPath}{versionSuffix}";
            }
            else
            {
                FfmpegStatusDetailText = result.ErrorMessage ?? "FFmpeg が見つかりません。";
            }

            if (savePathToSettings)
            {
                ScheduleSettingsSave(immediate: true);
            }
        }
        catch (OperationCanceledException)
        {
            // 後続の検証リクエストに置き換わった場合は無視
        }
        catch (Exception ex)
        {
            IsFfmpegAvailable = false;
            FfmpegStatusDetailText = $"FFmpeg 確認エラー: {ex.Message}";
        }
        finally
        {
            if (!_disposed && !cancellationToken.IsCancellationRequested)
            {
                IsValidatingFfmpeg = false;
            }
        }
    }

    private void ApplyLoadedSettings(AppSettings settings)
    {
        _isApplyingSettings = true;
        try
        {
            if (string.IsNullOrWhiteSpace(FfmpegPath)
                && !string.IsNullOrWhiteSpace(settings.ReplayGain?.FfmpegPath))
            {
                FfmpegPath = settings.ReplayGain.FfmpegPath;
            }

            var conv = settings.FlacConversion ?? FlacConversionSettings.CreateDefault();
            var level = conv.GetNormalizedCompressionLevel();
            SelectedCompressionLevelOption = FlacCompressionLevelOption.AllOptions
                .FirstOrDefault(o => o.Level == level)
                ?? FlacCompressionLevelOption.AllOptions.First(o => o.Level == FlacConversionRules.DefaultCompressionLevel);

            var bitDepthMode = conv.GetParsedBitDepthMode();
            SelectedBitDepthOption = FlacBitDepthOption.AllOptions
                .FirstOrDefault(o => o.Mode == bitDepthMode)
                ?? FlacBitDepthOption.AllOptions[0];

            var sampleRateMode = conv.GetParsedSampleRateMode();
            SelectedSampleRateOption = FlacSampleRateOption.AllOptions
                .FirstOrDefault(o => o.Mode == sampleRateMode)
                ?? FlacSampleRateOption.AllOptions[0];

            var outputMode = conv.GetParsedOutputDirectoryMode();
            IsCustomDirectoryOutput = outputMode == FlacConversionOutputDirectoryMode.CustomDirectory;
            IsSameAsSourceOutput = !IsCustomDirectoryOutput;
            CustomOutputDirectory = conv.CustomOutputDirectory ?? string.Empty;
            PreserveSubfolderStructure = conv.PreserveSubfolderStructure;

            var conflictMode = conv.GetParsedConflictMode();
            SelectedConflictModeOption = FlacConflictModeOption.AllOptions
                .FirstOrDefault(o => o.Mode == conflictMode)
                ?? FlacConflictModeOption.AllOptions[0];

            PreserveMetadata = conv.PreserveMetadata;
            PreserveArtwork = conv.PreserveArtwork;

            var maxParallelism = conv.GetNormalizedMaxParallelism();
            SelectedParallelismOption = FlacParallelismOption.AllOptions
                .FirstOrDefault(o => o.MaxParallelism == maxParallelism)
                ?? FlacParallelismOption.AllOptions[0];

            ApplyReplayGain = conv.ApplyReplayGain;
            var rgMode = conv.GetParsedReplayGainMode();
            IsReplayGainTrackOnlyMode = rgMode == ReplayGainCalculationMode.TrackOnly;
            IsReplayGainTrackAndAlbumMode = !IsReplayGainTrackOnlyMode;

            var rgGrouping = conv.GetParsedReplayGainAlbumGrouping();
            SelectedReplayGainAlbumGroupingOption = ReplayGainAlbumGroupingOption.AllOptions
                .FirstOrDefault(o => o.Mode == rgGrouping)
                ?? ReplayGainAlbumGroupingOption.AllOptions[0];

            var deletionMode = conv.GetParsedSourceDeletionMode();
            SelectedSourceDeletionModeOption = FlacSourceDeletionModeOption.AllOptions
                .FirstOrDefault(o => o.Mode == deletionMode)
                ?? FlacSourceDeletionModeOption.AllOptions[0];

            // 元ファイル削除 ON/OFF は永続化せず常に OFF
            DeleteSourceAfterConversion = false;
            AutoAppendToTrackList = conv.AutoAppendToTrackList;
        }
        finally
        {
            _isApplyingSettings = false;
        }
    }

    private void ScheduleSettingsSave(bool immediate = false)
    {
        if (_isApplyingSettings || _disposed || _appSettingsService is null)
        {
            return;
        }

        _settingsSaveCoordinator.Schedule(BuildSettingsSnapshot(), immediate);
    }

    private FlacConversionSettingsSnapshot BuildSettingsSnapshot()
    {
        var conversionSettings = new FlacConversionSettings
        {
            CompressionLevel = SelectedCompressionLevelOption?.Level ?? FlacConversionRules.DefaultCompressionLevel,
            BitDepthMode = (SelectedBitDepthOption?.Mode ?? FlacConversionBitDepthMode.Auto).ToString(),
            SampleRateMode = (SelectedSampleRateOption?.Mode ?? FlacConversionSampleRateMode.Original).ToString(),
            OutputDirectoryMode = (IsCustomDirectoryOutput
                ? FlacConversionOutputDirectoryMode.CustomDirectory
                : FlacConversionOutputDirectoryMode.SameAsSource).ToString(),
            CustomOutputDirectory = CustomOutputDirectory.Trim(),
            PreserveSubfolderStructure = PreserveSubfolderStructure,
            ConflictMode = (SelectedConflictModeOption?.Mode ?? FlacConversionConflictMode.Skip).ToString(),
            PreserveMetadata = PreserveMetadata,
            PreserveArtwork = PreserveArtwork,
            MaxParallelism = SelectedParallelismOption?.MaxParallelism ?? 0,
            ApplyReplayGain = ApplyReplayGain,
            ReplayGainMode = (IsReplayGainTrackOnlyMode
                ? ReplayGainCalculationMode.TrackOnly
                : ReplayGainCalculationMode.TrackAndAlbum).ToString(),
            ReplayGainAlbumGrouping = (SelectedReplayGainAlbumGroupingOption?.Mode
                                      ?? ReplayGainAlbumGroupingMode.ByAlbumTag).ToString(),
            SourceDeletionMode = (SelectedSourceDeletionModeOption?.Mode
                                  ?? FlacSourceDeletionMode.RecycleBin).ToString(),
            AutoAppendToTrackList = AutoAppendToTrackList
        };

        return new FlacConversionSettingsSnapshot(FfmpegPath.Trim(), conversionSettings);
    }

    private async Task PersistSettingsSnapshotAsync(
        FlacConversionSettingsSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (_appSettingsService is null)
        {
            return;
        }

        await _appSettingsService.UpdateAsync(settings =>
        {
            settings.ReplayGain ??= ReplayGainSettings.CreateDefault();
            settings.ReplayGain.FfmpegPath = snapshot.FfmpegPath;
            settings.FlacConversion = snapshot.ConversionSettings;
        }, cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _settingsSaveCoordinator.Dispose();

        _validationCts?.Cancel();
        _validationCts?.Dispose();
        _validationCts = null;

        _conversionCts?.Cancel();
        _conversionCts?.Dispose();
        _conversionCts = null;
    }

    private sealed record FlacConversionSettingsSnapshot(
        string FfmpegPath,
        FlacConversionSettings ConversionSettings);
}
