using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

public partial class MainWindowViewModel
{
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenCustomTagManagerAsync()
    {
        if (_dialogService is null || IsBusy)
        {
            return;
        }

        var currentSnapshot = CustomTagCatalog.GetSnapshot();
        var savedColumnKeys = ColumnSettings.GetSavedCustomColumnKeys();
        var managerResult = await _dialogService.ShowCustomTagManagerAsync(currentSnapshot, savedColumnKeys);
        if (managerResult is null)
        {
            return;
        }

        var definitionsChanged = !CustomTagDefinitionRules.SequenceEqual(currentSnapshot, managerResult.Definitions);
        if (definitionsChanged)
        {
            CustomTagCatalog.ApplyDefinitions(managerResult.Definitions);
        }

        var cleanedCount = managerResult.CleanupUnusedColumnSettings
            ? ColumnSettings.CleanupUnusedCustomColumnSettings(CustomTagCatalog.Definitions.Select(d => d.Key))
            : 0;

        if (cleanedCount > 0 && !definitionsChanged)
        {
            StatusMessage = $"未使用の独自タグ列設定 {cleanedCount} 件をクリーンアップしました";
        }
        else if (cleanedCount > 0)
        {
            StatusMessage = $"独自タグ定義を更新しました（{CustomTagCatalog.Definitions.Count} 件・未使用の列設定 {cleanedCount} 件をクリーンアップ）";
        }
        else
        {
            StatusMessage = $"独自タグ定義を更新しました（{CustomTagCatalog.Definitions.Count} 件）";
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenFlacConversionAsync()
    {
        await OpenFlacConversionCoreAsync(
            initialItems: [],
            launchedFromDrop: false,
            hadFlacFilesFromDrop: false,
            previousDropStatusMessage: null);
    }

    [RelayCommand(CanExecute = nameof(CanOpenFilenameFormatReplace))]
    private async Task OpenFilenameFormatReplaceAsync()
    {
        if (_dialogService is null || IsBusy || Tracks.Count == 0)
        {
            return;
        }

        var allInputs = Tracks.Select(t => t.ToFilenameFormatInput()).ToList();
        var selectedPaths = GetSelectedTracksSnapshot().Select(t => t.FilePath).ToList();
        var context = new FilenameFormatDialogContext(
            AllTracks: allInputs,
            SelectedTrackPaths: selectedPaths,
            PreferSelectedTracks: HasMultipleSelectedTracks,
            CustomTagDefinitions: CustomTagCatalog.GetSnapshot());

        var dialogResult = await _dialogService.ShowFilenameFormatReplaceAsync(context);
        if (dialogResult is null)
        {
            return;
        }

        var tracksByPath = BuildTracksByPathMap();
        var appliedCount = 0;

        RunBatchTrackUpdate(() =>
        {
            foreach (var entry in dialogResult.Replacements)
            {
                if (tracksByPath.TryGetValue(entry.OriginalFilePath, out var track)
                    && track.ApplyFormattedFileName(entry.NewFileName))
                {
                    appliedCount++;
                }
            }
        });

        RefreshDirtyState();
        if (SearchReplace.IsOpen)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        if (appliedCount > 0)
        {
            StatusMessage = dialogResult.SkippedWarningCount > 0
                ? $"{appliedCount} 件のファイル名を書式置換しました（警告 {dialogResult.SkippedWarningCount} 件スキップ・未保存）"
                : $"{appliedCount} 件のファイル名を書式置換しました（未保存）";
        }
        else if (dialogResult.SkippedWarningCount > 0)
        {
            StatusMessage = $"警告のためファイル名の置換はすべてスキップされました（{dialogResult.SkippedWarningCount} 件）";
        }
        else
        {
            StatusMessage = "書式置換によるファイル名の変更はありませんでした";
        }
    }

    [RelayCommand(CanExecute = nameof(CanCalculateReplayGain))]
    private async Task CalculateReplayGainAsync()
    {
        await OpenReplayGainDialogCoreAsync(preferSelectedTracks: HasMultipleSelectedTracks);
    }

    [RelayCommand(CanExecute = nameof(CanCalculateReplayGainSelected))]
    private async Task CalculateReplayGainSelectedAsync()
    {
        await OpenReplayGainDialogCoreAsync(preferSelectedTracks: true);
    }

    [RelayCommand(CanExecute = nameof(CanClearSelectedReplayGain))]
    private async Task ClearSelectedReplayGainAsync()
    {
        var targets = GetSelectedTracksSnapshot();
        await ClearReplayGainCoreAsync(targets, autoSave: false);
    }

    [RelayCommand(CanExecute = nameof(CanClearAllReplayGain))]
    private async Task ClearAllReplayGainAsync()
    {
        var targets = Tracks.ToList();
        await ClearReplayGainCoreAsync(targets, autoSave: false);
    }

    [RelayCommand(CanExecute = nameof(CanPasteTsv))]
    private async Task PasteTsvAsync(TsvPasteRequest? request)
    {
        if (_clipboardService is null || _tsvPasteService is null || Tracks.Count == 0)
        {
            return;
        }

        string? clipboardText;
        try
        {
            clipboardText = await _clipboardService.GetTextAsync();
        }
        catch (Exception ex)
        {
            StatusMessage = $"クリップボード読み取りエラー: {ex.Message}";
            return;
        }

        var parsedRows = _tsvPasteService.Parse(clipboardText);
        if (parsedRows.Count == 0)
        {
            StatusMessage = "クリップボードに貼り付け可能なテキストがありません";
            return;
        }

        var (orderedTracks, startRowIndex, orderedColumns, startColumnIndex) = ResolvePasteTarget(request);
        if (orderedTracks.Count == 0 || orderedColumns.Count == 0)
        {
            StatusMessage = "貼り付け対象のトラックまたは列がありません";
            return;
        }

        var readOnlyColumnMode = PasteSettings.ReadOnlyColumnMode;
        var appliedCells = 0;
        var skippedReadOnlyCells = 0;
        var skippedInvalidCells = 0;
        var truncatedRows = 0;
        var truncatedCells = 0;
        var bypassedReadOnlyColumns = 0;
        var affectedRows = new HashSet<int>();
        var affectedColumns = new HashSet<int>();

        for (var rowOffset = 0; rowOffset < parsedRows.Count; rowOffset++)
        {
            var targetRowIndex = startRowIndex + rowOffset;
            if (targetRowIndex < 0 || targetRowIndex >= orderedTracks.Count)
            {
                truncatedRows += parsedRows.Count - rowOffset;
                break;
            }

            var track = orderedTracks[targetRowIndex];
            var sourceCells = parsedRows[rowOffset];
            var columnPlan = _tsvPasteService.BuildColumnPlan(
                orderedColumns,
                startColumnIndex,
                sourceCells.Count,
                readOnlyColumnMode);
            truncatedCells += columnPlan.TruncatedCellCount;
            bypassedReadOnlyColumns += columnPlan.BypassedReadOnlyColumnCount;

            foreach (var mapping in columnPlan.Mappings)
            {
                var outcome = track.ApplyGridCellValue(mapping.ColumnId, sourceCells[mapping.SourceCellIndex]);
                switch (outcome)
                {
                    case GridCellApplyResult.Applied:
                        appliedCells++;
                        affectedRows.Add(targetRowIndex);
                        affectedColumns.Add(mapping.TargetColumnIndex);
                        break;

                    case GridCellApplyResult.SkippedReadOnly:
                        skippedReadOnlyCells++;
                        break;

                    case GridCellApplyResult.SkippedInvalid:
                        skippedInvalidCells++;
                        break;
                }
            }
        }

        RefreshDirtyState();
        if (SearchReplace.IsOpen)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        StatusMessage = BuildPasteStatusMessage(
            affectedRows.Count,
            affectedColumns.Count,
            appliedCells,
            skippedReadOnlyCells,
            skippedInvalidCells,
            truncatedRows,
            truncatedCells,
            bypassedReadOnlyColumns > 0);
    }

    private async Task OpenFlacConversionCoreAsync(
        IReadOnlyList<ConvertibleMediaItem> initialItems,
        bool launchedFromDrop,
        bool hadFlacFilesFromDrop,
        string? previousDropStatusMessage)
    {
        if (_dialogService is null || IsBusy)
        {
            if (launchedFromDrop)
            {
                ApplyUnconvertedDropStatusMessage(initialItems.Count, hadFlacFilesFromDrop, previousDropStatusMessage);
            }

            return;
        }

        var initialFfmpegPath = string.Empty;
        if (_appSettingsService is not null)
        {
            try
            {
                var loadResult = await _appSettingsService.LoadAsync();
                initialFfmpegPath = loadResult.Settings.ReplayGain?.FfmpegPath ?? string.Empty;
            }
            catch
            {
                // 設定読み込みエラー時は自動検出として続行
            }
        }

        var dialogResult = await _dialogService.ShowFlacConversionAsync(
            new FlacConversionDialogContext(initialItems, initialFfmpegPath));

        if (dialogResult is null)
        {
            if (launchedFromDrop)
            {
                ApplyUnconvertedDropStatusMessage(initialItems.Count, hadFlacFilesFromDrop, previousDropStatusMessage);
            }

            return;
        }

        if (dialogResult.AutoAppendEnabled
            && dialogResult.ConvertedFlacPathsToAppend.Count > 0
            && _flacTagService is not null)
        {
            var existingPaths = new HashSet<string>(
                Tracks.Select(t => NormalizeFilePath(t.FilePath)),
                StringComparer.OrdinalIgnoreCase);

            var pathsToLoad = new List<string>(dialogResult.ConvertedFlacPathsToAppend.Count);
            var preFilteredDuplicateCount = 0;

            foreach (var flacPath in dialogResult.ConvertedFlacPathsToAppend)
            {
                var normalized = NormalizeFilePath(flacPath);
                if (existingPaths.Contains(normalized))
                {
                    preFilteredDuplicateCount++;
                }
                else
                {
                    pathsToLoad.Add(flacPath);
                }
            }

            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = new CancellationTokenSource();
            var cancellationToken = _loadCts.Token;

            IsLoading = true;
            StatusMessage = AppendLoadingStatusMessage;

            try
            {
                var loadResult = pathsToLoad.Count > 0
                    ? await _flacTagService.LoadTracksFromFilesAsync(pathsToLoad, cancellationToken)
                    : new TrackLoadResult();

                var sourceLabel = BuildFileSelectionSourceLabel(dialogResult.ConvertedFlacPathsToAppend);
                AppendTracks(loadResult, sourceLabel, preFilteredDuplicateCount);
                StatusMessage = BuildFlacConversionStatusMessage(dialogResult, StatusMessage);
            }
            catch (OperationCanceledException)
            {
                StatusMessage = LoadCanceledStatusMessage;
            }
            catch (Exception ex)
            {
                StatusMessage = $"FLAC変換後の追加読み込みエラー: {ex.Message}";
            }
            finally
            {
                IsLoading = false;
            }

            return;
        }

        StatusMessage = BuildFlacConversionStatusMessage(dialogResult, appendedNotice: null);
    }

    private void ApplyUnconvertedDropStatusMessage(
        int convertibleItemCount,
        bool hadFlacFilesFromDrop,
        string? previousDropStatusMessage)
    {
        if (hadFlacFilesFromDrop)
        {
            StatusMessage = $"{previousDropStatusMessage}（非FLACの音声・動画 {convertibleItemCount} 件はスキップしました）";
        }
        else
        {
            StatusMessage = $"追加対象のFLACファイルはありません（非FLACの音声・動画ファイル {convertibleItemCount} 件を検出）";
        }
    }

    private static string BuildFlacConversionStatusMessage(
        FlacConversionDialogResult result,
        string? appendedNotice)
    {
        var summaryParts = new List<string>(4)
        {
            $"成功 {result.TotalConvertedCount} 件"
        };

        if (result.TotalSkippedCount > 0)
        {
            summaryParts.Add($"スキップ {result.TotalSkippedCount} 件");
        }

        if (result.TotalFailedCount > 0)
        {
            summaryParts.Add($"失敗 {result.TotalFailedCount} 件");
        }

        if (result.TotalDeletedSourceCount > 0)
        {
            summaryParts.Add($"元削除 {result.TotalDeletedSourceCount} 件");
        }

        var summaryText = string.Join("・", summaryParts);
        if (!string.IsNullOrWhiteSpace(appendedNotice))
        {
            return $"FLAC変換完了（{summaryText}）— {appendedNotice}";
        }

        if (result.TotalConvertedCount > 0)
        {
            return $"FLAC変換が完了しました（{summaryText}）";
        }

        if (result.TotalSkippedCount > 0 && result.TotalFailedCount == 0)
        {
            return $"FLAC変換: 同名の .flac が存在するため {result.TotalSkippedCount} 件スキップされました";
        }

        return $"FLAC変換に失敗しました（{summaryText}）";
    }

    private async Task OpenReplayGainDialogCoreAsync(bool preferSelectedTracks)
    {
        if (_dialogService is null || IsBusy || Tracks.Count == 0)
        {
            return;
        }

        var initialFfmpegPath = string.Empty;
        if (_appSettingsService is not null)
        {
            try
            {
                var loadResult = await _appSettingsService.LoadAsync();
                initialFfmpegPath = loadResult.Settings.ReplayGain?.FfmpegPath ?? string.Empty;
            }
            catch
            {
                // 設定読み込みエラー時は自動検出として続行
            }
        }

        var allInputs = Tracks.Select(t => t.ToReplayGainInput()).ToList();
        var selectedInputs = GetSelectedTracksSnapshot().Select(t => t.ToReplayGainInput()).ToList();

        var context = new ReplayGainDialogContext(
            AllTracks: allInputs,
            SelectedTracks: selectedInputs,
            PreferSelectedTracks: preferSelectedTracks,
            InitialFfmpegPath: initialFfmpegPath);

        var dialogResult = await _dialogService.ShowReplayGainAsync(context);
        if (dialogResult is null)
        {
            return;
        }

        var tracksByPath = BuildTracksByPathMap();

        if (dialogResult.Action == ReplayGainDialogAction.ClearTags)
        {
            var clearTargets = new List<TrackItemViewModel>();
            if (dialogResult.ClearTargetFilePaths is not null)
            {
                foreach (var path in dialogResult.ClearTargetFilePaths)
                {
                    if (tracksByPath.TryGetValue(path, out var target))
                    {
                        clearTargets.Add(target);
                    }
                }
            }

            await ClearReplayGainCoreAsync(clearTargets, autoSave: dialogResult.AutoSaveAfterApply);
            return;
        }

        if (dialogResult.TrackResults.Count == 0)
        {
            return;
        }

        var updatedTracks = new List<TrackItemViewModel>(dialogResult.TrackResults.Count);
        var changedCount = 0;

        RunBatchTrackUpdate(() =>
        {
            foreach (var item in dialogResult.TrackResults)
            {
                if (!item.Succeeded || !tracksByPath.TryGetValue(item.FilePath, out var track))
                {
                    continue;
                }

                if (track.ApplyReplayGain(item))
                {
                    changedCount++;
                }

                updatedTracks.Add(track);
            }
        });

        RefreshDirtyState();
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        if (SearchReplace.IsOpen)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        if (updatedTracks.Count == 0)
        {
            return;
        }

        if (dialogResult.AutoSaveAfterApply)
        {
            await AutoSaveReplayGainChangesAsync(
                updatedTracks,
                actionSummary: "ReplayGain を反映",
                noSaveNeededMessage: "計算結果は既存の ReplayGain タグと同一でした（保存不要）");
            return;
        }

        StatusMessage = changedCount > 0
            ? $"{changedCount} 件のトラックに ReplayGain タグを反映しました（未保存）"
            : "計算結果は既存の ReplayGain タグと同一でした";
    }

    private async Task ClearReplayGainCoreAsync(IReadOnlyList<TrackItemViewModel> targets, bool autoSave)
    {
        if (IsBusy || targets.Count == 0)
        {
            return;
        }

        var clearedTracks = new List<TrackItemViewModel>(targets.Count);
        RunBatchTrackUpdate(() =>
        {
            foreach (var target in targets)
            {
                if (target.ClearReplayGainTags())
                {
                    clearedTracks.Add(target);
                }
            }
        });

        RefreshDirtyState();
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        if (SearchReplace.IsOpen)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        if (clearedTracks.Count == 0)
        {
            StatusMessage = "クリア対象の ReplayGain タグはありませんでした";
            return;
        }

        if (autoSave)
        {
            await AutoSaveReplayGainChangesAsync(
                clearedTracks,
                actionSummary: "ReplayGain タグをクリア",
                noSaveNeededMessage: "ReplayGain タグをクリアしました（保存不要）");
            return;
        }

        var skippedCount = targets.Count - clearedTracks.Count;
        if (targets.Count == 1)
        {
            StatusMessage = $"{clearedTracks[0].FileName} の ReplayGain タグをクリアしました（未保存）";
        }
        else if (skippedCount > 0)
        {
            StatusMessage = $"{clearedTracks.Count} 件のトラックから ReplayGain タグをクリアしました（未設定 {skippedCount} 件・未保存）";
        }
        else
        {
            StatusMessage = $"{clearedTracks.Count} 件のトラックから ReplayGain タグをクリアしました（未保存）";
        }
    }

    private async Task AutoSaveReplayGainChangesAsync(
        IReadOnlyList<TrackItemViewModel> affectedTracks,
        string actionSummary,
        string noSaveNeededMessage)
    {
        var savableDirtyTracks = affectedTracks
            .Where(t => t.IsDirty && !t.HasValidationErrors)
            .Distinct()
            .ToList();
        var invalidDirtyCount = affectedTracks.Count(t => t.IsDirty && t.HasValidationErrors);

        if (savableDirtyTracks.Count > 0)
        {
            await SaveTracksCoreAsync(savableDirtyTracks, useSingleFileNameStatus: savableDirtyTracks.Count == 1);
            if (invalidDirtyCount > 0)
            {
                StatusMessage = $"{StatusMessage}（入力エラーのある {invalidDirtyCount} 件は未保存）";
            }
        }
        else if (invalidDirtyCount > 0)
        {
            StatusMessage = $"{actionSummary}しましたが、入力エラーのある {invalidDirtyCount} 件は自動保存できませんでした（未保存）";
        }
        else
        {
            StatusMessage = noSaveNeededMessage;
        }
    }

    private (
        IReadOnlyList<TrackItemViewModel> OrderedTracks,
        int StartRowIndex,
        IReadOnlyList<TrackGridColumnId> OrderedColumns,
        int StartColumnIndex) ResolvePasteTarget(TsvPasteRequest? request)
    {
        var tracksByPath = BuildTracksByPathMap();
        var orderedTracks = new List<TrackItemViewModel>(Tracks.Count);
        if (request is { OrderedFilePaths.Count: > 0 })
        {
            foreach (var path in request.OrderedFilePaths)
            {
                if (tracksByPath.TryGetValue(path, out var track))
                {
                    orderedTracks.Add(track);
                }
            }
        }

        int startRowIndex;
        if (orderedTracks.Count > 0 && request is not null)
        {
            startRowIndex = Math.Clamp(request.StartRowIndex, 0, orderedTracks.Count - 1);
        }
        else
        {
            orderedTracks.AddRange(Tracks);
            startRowIndex = SelectedTrack is not null
                ? Math.Max(0, Tracks.IndexOf(SelectedTrack))
                : 0;
        }

        IReadOnlyList<TrackGridColumnId> orderedColumns;
        int startColumnIndex;
        if (request is { OrderedColumns.Count: > 0 })
        {
            orderedColumns = request.OrderedColumns;
            startColumnIndex = Math.Clamp(request.StartColumnIndex, 0, orderedColumns.Count - 1);
        }
        else
        {
            var visibleColumns = ColumnSettings.GetVisibleOrderedColumns();
            orderedColumns = visibleColumns;
            startColumnIndex = 0;
            for (var i = 0; i < visibleColumns.Count; i++)
            {
                if (visibleColumns[i].IsEditable)
                {
                    startColumnIndex = i;
                    break;
                }
            }
        }

        return (orderedTracks, startRowIndex, orderedColumns, startColumnIndex);
    }

    private static string BuildPasteStatusMessage(
        int affectedRowCount,
        int affectedColumnCount,
        int appliedCells,
        int skippedReadOnlyCells,
        int skippedInvalidCells,
        int truncatedRows,
        int truncatedCells,
        bool bypassedReadOnlyColumns)
    {
        var notes = new List<string>(5);
        if (appliedCells > 0 && bypassedReadOnlyColumns)
        {
            notes.Add("編集不可列をスキップして適用");
        }

        if (skippedReadOnlyCells > 0)
        {
            notes.Add($"読み取り専用 {skippedReadOnlyCells} 件スキップ");
        }

        if (skippedInvalidCells > 0)
        {
            notes.Add($"書式不正 {skippedInvalidCells} 件スキップ");
        }

        if (truncatedRows > 0)
        {
            notes.Add($"範囲外 {truncatedRows} 行切り捨て");
        }

        if (truncatedCells > 0)
        {
            notes.Add($"列超過 {truncatedCells} セル切り捨て");
        }

        if (appliedCells == 0)
        {
            return notes.Count > 0
                ? $"貼り付け可能な編集セルがありませんでした（{string.Join("・", notes)}）"
                : "貼り付け可能な編集セルがありませんでした";
        }

        if (notes.Count > 0)
        {
            return $"{affectedRowCount} 行 × {affectedColumnCount} 列（{appliedCells} セル）を貼り付けました（{string.Join("・", notes)}・未保存）";
        }

        return $"{affectedRowCount} 行 × {affectedColumnCount} 列（{appliedCells} セル）を貼り付けました（未保存）";
    }
}
