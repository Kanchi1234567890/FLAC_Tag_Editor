using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

public partial class MainWindowViewModel
{
    private const string OpenFolderDialogTitle = "FLACフォルダを選択";
    private const string AppendFolderDialogTitle = "追加するFLACフォルダを選択";
    private const string OpenFilesDialogTitle = "FLACファイルを選択";
    private const string AppendFilesDialogTitle = "追加するFLACファイルを選択";
    private const string SaveWhileBusyMessage = "他の処理の完了後に再度お試しください";
    private const string ClearedTracksStatusMessage = "一覧をクリアしました";
    private const string DropScanningStatusMessage = "ドロップされた項目を確認中...";
    private const string AppendLoadingStatusMessage = "FLACファイルを追加読み込み中...";
    private const string ReplaceLoadingStatusMessage = "FLACファイルを読み込み中...";
    private const string LoadCanceledStatusMessage = "読み込みをキャンセルしました";
    private const string DroppedPathsEmptyStatusMessage = "ドロップされたファイルまたはフォルダを取得できませんでした";
    private const string DroppedUnsupportedOnlyStatusMessage = "ドロップされた項目に対象のFLAC／音声・動画ファイルが含まれていません";
    private const string AppendNoTargetFlacStatusMessage = "追加対象のFLACファイルが見つかりませんでした";

    private enum UnsavedChangesPromptReason
    {
        ApplicationClose,
        ReplaceTracks,
        ClearTracks
    }

    /// <summary>
    /// 直近のドロップ操作で検出された非FLAC変換対象メディア項目一覧。
    /// </summary>
    public IReadOnlyList<ConvertibleMediaItem> LastDroppedConvertibleItems { get; private set; } = [];

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenFolderAsync()
    {
        if (_fileDialogService is null || _flacTagService is null)
        {
            return;
        }

        var folderPath = await _fileDialogService.OpenFolderAsync(OpenFolderDialogTitle);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        if (!await ConfirmUnsavedChangesBeforeActionAsync(UnsavedChangesPromptReason.ReplaceTracks))
        {
            return;
        }

        await LoadCoreAsync(
            ct => _flacTagService.LoadTracksFromFolderAsync(folderPath, includeSubdirectories: true, ct),
            folderPath,
            TrackLoadMode.Replace);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task AppendFolderAsync()
    {
        if (_fileDialogService is null || _flacTagService is null)
        {
            return;
        }

        var folderPath = await _fileDialogService.OpenFolderAsync(AppendFolderDialogTitle);
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        await LoadCoreAsync(
            ct => _flacTagService.LoadTracksFromFolderAsync(folderPath, includeSubdirectories: true, ct),
            folderPath,
            TrackLoadMode.Append);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenFilesAsync()
    {
        if (_fileDialogService is null || _flacTagService is null)
        {
            return;
        }

        var filePaths = await _fileDialogService.OpenFlacFilesAsync(OpenFilesDialogTitle);
        if (filePaths.Count == 0)
        {
            return;
        }

        if (!await ConfirmUnsavedChangesBeforeActionAsync(UnsavedChangesPromptReason.ReplaceTracks))
        {
            return;
        }

        var sourceLabel = BuildFileSelectionSourceLabel(filePaths);

        await LoadCoreAsync(
            ct => _flacTagService.LoadTracksFromFilesAsync(filePaths, ct),
            sourceLabel,
            TrackLoadMode.Replace);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task AppendFilesAsync()
    {
        if (_fileDialogService is null || _flacTagService is null)
        {
            return;
        }

        var filePaths = await _fileDialogService.OpenFlacFilesAsync(AppendFilesDialogTitle);
        if (filePaths.Count == 0)
        {
            return;
        }

        var sourceLabel = BuildFileSelectionSourceLabel(filePaths);

        await LoadCoreAsync(
            ct => _flacTagService.LoadTracksFromFilesAsync(filePaths, ct),
            sourceLabel,
            TrackLoadMode.Append);
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task DropTracksAsync(IReadOnlyList<string>? droppedPaths)
    {
        if (_flacTagService is null || _mediaPathClassifierService is null || IsBusy)
        {
            return;
        }

        if (droppedPaths is null || droppedPaths.Count == 0)
        {
            StatusMessage = DroppedPathsEmptyStatusMessage;
            return;
        }

        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var cancellationToken = _loadCts.Token;

        DroppedMediaClassificationResult? classification = null;
        var hadFlacFiles = false;

        IsLoading = true;
        StatusMessage = DropScanningStatusMessage;

        try
        {
            classification = await _mediaPathClassifierService.ClassifyPathsAsync(
                droppedPaths,
                includeSubdirectories: true,
                cancellationToken);

            if (classification.HasFlacFiles)
            {
                hadFlacFiles = true;
                var sourceLabel = BuildDropSourceLabel(classification.ValidSourcePaths, classification.FlacFilePaths);
                await LoadAndAppendNewFlacFilesAsync(
                    classification.FlacFilePaths,
                    sourceLabel,
                    cancellationToken);
            }
            else if (!classification.HasConvertibleMedia)
            {
                StatusMessage = classification.UnsupportedFileCount > 0
                    ? DroppedUnsupportedOnlyStatusMessage
                    : AppendNoTargetFlacStatusMessage;
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = LoadCanceledStatusMessage;
            return;
        }
        catch (Exception ex)
        {
            StatusMessage = $"読み込みエラー: {ex.Message}";
            return;
        }
        finally
        {
            IsLoading = false;
        }

        if (classification is { HasConvertibleMedia: true })
        {
            await HandleDroppedConvertibleMediaAsync(classification.ConvertibleItems, hadFlacFiles);
        }
        else
        {
            LastDroppedConvertibleItems = [];
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearTracks))]
    private async Task ClearTrackListAsync()
    {
        if (!HasTracks || IsBusy)
        {
            return;
        }

        if (!await ConfirmUnsavedChangesBeforeActionAsync(UnsavedChangesPromptReason.ClearTracks))
        {
            return;
        }

        SearchReplace.ResetForClearedTracks();
        ClearTracks();
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        CurrentSourcePath = string.Empty;
        OnPropertyChanged(nameof(HasTracks));
        RefreshDirtyState();
        StatusMessage = ClearedTracksStatusMessage;
    }

    [RelayCommand(CanExecute = nameof(CanSaveSelected))]
    private async Task SaveSelectedAsync()
    {
        var selectedTracks = GetSelectedTracksSnapshot();
        var isSingleSelection = selectedTracks.Count == 1;
        var dirtySelectedTracks = selectedTracks
            .Where(t => t.IsDirty)
            .ToList();
        if (dirtySelectedTracks.Count == 0)
        {
            return;
        }

        if (dirtySelectedTracks.Count == 1 && dirtySelectedTracks[0].HasValidationErrors)
        {
            StatusMessage = $"保存エラー ({dirtySelectedTracks[0].FileName}): {dirtySelectedTracks[0].ValidationErrorMessage}";
            return;
        }

        // 保存に伴うグループ再整理・フィルタ再評価で順序が変わる前に次行のトラック参照を特定する
        var nextTrack = isSingleSelection
            ? ResolveNextDisplayedTrack(selectedTracks[0])
            : null;

        var succeeded = await SaveTracksCoreAsync(
            dirtySelectedTracks,
            useSingleFileNameStatus: dirtySelectedTracks.Count == 1);

        if (succeeded
            && isSingleSelection
            && nextTrack is not null
            && DisplayedTracks.Contains(nextTrack))
        {
            SelectedTrack = nextTrack;
            ReplaceSelectedTracks([nextTrack]);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveAll))]
    private async Task SaveAllAsync()
    {
        await SaveAllCoreAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRevertSelected))]
    private void RevertSelected()
    {
        var dirtySelectedTracks = GetSelectedTracksSnapshot()
            .Where(t => t.IsDirty)
            .ToList();
        if (dirtySelectedTracks.Count == 0)
        {
            return;
        }

        var statusMessage = dirtySelectedTracks.Count == 1
            ? $"{dirtySelectedTracks[0].FileName} の変更を破棄しました"
            : $"選択中の {dirtySelectedTracks.Count} 件の変更を破棄しました";

        RevertTracksCore(dirtySelectedTracks, statusMessage);
    }

    [RelayCommand(CanExecute = nameof(CanRevertAll))]
    private void RevertAll()
    {
        var dirtyTracks = Tracks.Where(t => t.IsDirty).ToList();
        if (dirtyTracks.Count == 0)
        {
            return;
        }

        RevertTracksCore(dirtyTracks, $"{dirtyTracks.Count} 件の変更を破棄しました");
    }

    private void RevertTracksCore(IReadOnlyList<TrackItemViewModel> dirtyTracks, string statusMessage)
    {
        RunBatchTrackUpdate(() =>
        {
            foreach (var item in dirtyTracks)
            {
                item.RevertChanges();
            }
        });

        BulkTagEditor.ResetDraftAll();
        RefreshDirtyState();
        Grouping.RequestRefresh();
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        if (SearchReplace.IsOpen)
        {
            SearchReplace.RefreshResults(notifyFilter: true);
        }

        StatusMessage = statusMessage;
    }

    private TrackItemViewModel? ResolveNextDisplayedTrack(TrackItemViewModel currentTrack)
    {
        IReadOnlyList<TrackItemViewModel>? orderedTracks = null;
        if (_displayedTrackOrderProvider is not null)
        {
            try
            {
                orderedTracks = _displayedTrackOrderProvider();
            }
            catch
            {
                orderedTracks = null;
            }
        }

        if (orderedTracks is null || orderedTracks.Count == 0)
        {
            orderedTracks = DisplayedTracks;
        }

        for (var i = 0; i < orderedTracks.Count; i++)
        {
            if (ReferenceEquals(orderedTracks[i], currentTrack))
            {
                return i + 1 < orderedTracks.Count ? orderedTracks[i + 1] : null;
            }
        }

        return null;
    }

    private async Task<bool> SaveAllCoreAsync()
    {
        var dirtyTracks = Tracks.Where(t => t.IsDirty).ToList();
        if (dirtyTracks.Count == 0)
        {
            return true;
        }

        var succeeded = await SaveTracksCoreAsync(dirtyTracks, useSingleFileNameStatus: false);
        return succeeded && !HasDirtyTracks;
    }

    private async Task<bool> SaveTracksCoreAsync(
        IReadOnlyList<TrackItemViewModel> targetTracks,
        bool useSingleFileNameStatus)
    {
        if (_flacTagService is null)
        {
            return false;
        }

        if (IsBusy)
        {
            StatusMessage = SaveWhileBusyMessage;
            return false;
        }

        if (targetTracks.Count == 0)
        {
            return true;
        }

        _saveCts?.Dispose();
        _saveCts = new CancellationTokenSource();
        var cancellationToken = _saveCts.Token;

        IsSaving = true;
        StatusMessage = useSingleFileNameStatus
            ? $"{targetTracks[0].FileName} を保存中..."
            : $"{targetTracks.Count} 件のFLACファイルを保存中...";

        var playbackSnapshot = AudioPlayer.SuspendForFileModification(targetTracks.Select(t => t.FilePath));
        var savedTrackItemsByOriginalPath = new Dictionary<string, TrackItemViewModel>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var editedTracks = targetTracks.Select(t => t.BuildEditedTrack()).ToList();
            var result = await _flacTagService.SaveTracksAsync(editedTracks, cancellationToken);

            var savedByOriginalPath = new Dictionary<string, FlacTrack>(StringComparer.OrdinalIgnoreCase);
            if (result.SavedEntries.Count > 0)
            {
                foreach (var entry in result.SavedEntries)
                {
                    savedByOriginalPath[entry.OriginalFilePath] = entry.Track;
                }
            }
            else
            {
                foreach (var saved in result.SavedTracks)
                {
                    savedByOriginalPath[saved.FilePath] = saved;
                }
            }

            RunBatchTrackUpdate(() =>
            {
                foreach (var item in targetTracks)
                {
                    var originalPath = item.FilePath;
                    if (savedByOriginalPath.TryGetValue(originalPath, out var savedTrack))
                    {
                        item.AcceptChanges(savedTrack);
                        savedTrackItemsByOriginalPath[originalPath] = item;
                    }
                }
            });

            RefreshDirtyState();
            if (savedTrackItemsByOriginalPath.Count > 0)
            {
                Grouping.RequestRefresh();
            }

            SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
            if (SearchReplace.IsOpen)
            {
                SearchReplace.RefreshResults(notifyFilter: true);
            }

            if (useSingleFileNameStatus)
            {
                StatusMessage = result.Errors.Count > 0
                    ? $"保存エラー ({targetTracks[0].FileName}): {result.Errors[0].Message}"
                    : $"{targetTracks[0].FileName} を保存しました";
            }
            else
            {
                StatusMessage = BuildSaveStatusMessage(result);
            }

            return result.Errors.Count == 0 && targetTracks.All(t => !t.IsDirty);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "保存をキャンセルしました";
            return false;
        }
        catch (Exception ex)
        {
            StatusMessage = useSingleFileNameStatus
                ? $"保存エラー ({targetTracks[0].FileName}): {ex.Message}"
                : $"一括保存エラー: {ex.Message}";
            return false;
        }
        finally
        {
            IsSaving = false;
            AudioPlayer.ResumeAfterFileModification(playbackSnapshot, savedTrackItemsByOriginalPath);
        }
    }

    private async Task<bool> ConfirmUnsavedChangesBeforeActionAsync(UnsavedChangesPromptReason reason)
    {
        if (!HasDirtyTracks || _dialogService is null)
        {
            return true;
        }

        var invalidDirtyCount = Tracks.Count(t => t.IsDirty && t.HasValidationErrors);
        var canSaveAll = invalidDirtyCount == 0 && !IsBusy;

        string? warningMessage = null;
        if (invalidDirtyCount > 0)
        {
            warningMessage = $"入力エラー（予約キー・ファイル名重複など）がある未保存トラックが {invalidDirtyCount} 件あるため、そのまま保存できません。エラーを修正するか、変更を破棄して続行してください。";
        }
        else if (IsBusy)
        {
            warningMessage = "他の処理が実行中のため、いま保存することはできません。処理完了を待つか、変更を破棄して続行してください。";
        }

        var context = reason switch
        {
            UnsavedChangesPromptReason.ApplicationClose => new UnsavedChangesPromptContext(
                Title: "未保存の変更があります",
                Message: $"未保存の変更が {DirtyTrackCount} 件あります。アプリケーションを終了する前に保存しますか？",
                WarningMessage: warningMessage,
                SaveButtonText: "保存して終了",
                DiscardButtonText: "破棄して終了",
                CancelButtonText: "キャンセル",
                CanSave: canSaveAll),
            UnsavedChangesPromptReason.ClearTracks => new UnsavedChangesPromptContext(
                Title: "未保存の変更があります",
                Message: $"未保存の変更が {DirtyTrackCount} 件あります。一覧をクリアする前に保存しますか？",
                WarningMessage: warningMessage,
                SaveButtonText: "保存してクリア",
                DiscardButtonText: "破棄してクリア",
                CancelButtonText: "キャンセル",
                CanSave: canSaveAll),
            _ => new UnsavedChangesPromptContext(
                Title: "未保存の変更があります",
                Message: $"未保存の変更が {DirtyTrackCount} 件あります。一覧を置き換えて読み込み直す前に保存しますか？",
                WarningMessage: warningMessage,
                SaveButtonText: "保存して開く",
                DiscardButtonText: "破棄して開く",
                CancelButtonText: "キャンセル",
                CanSave: canSaveAll)
        };

        var action = await _dialogService.ConfirmUnsavedChangesAsync(context);
        return action switch
        {
            UnsavedChangesAction.SaveAndContinue => await SaveAllCoreAsync(),
            UnsavedChangesAction.DiscardAndContinue => true,
            _ => false
        };
    }

    private async Task LoadCoreAsync(
        Func<CancellationToken, Task<TrackLoadResult>> loadOperation,
        string sourceDescription,
        TrackLoadMode loadMode)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var cancellationToken = _loadCts.Token;

        IsLoading = true;
        StatusMessage = loadMode == TrackLoadMode.Append
            ? AppendLoadingStatusMessage
            : ReplaceLoadingStatusMessage;

        try
        {
            var result = await loadOperation(cancellationToken);
            if (loadMode == TrackLoadMode.Append)
            {
                AppendTracks(result, sourceDescription);
            }
            else
            {
                ReplaceTracks(result, sourceDescription);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = LoadCanceledStatusMessage;
        }
        catch (Exception ex)
        {
            StatusMessage = $"読み込みエラー: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// 既存のトラック一覧と重複するパスを事前除外した上で FLAC ファイルを読み込み、一覧末尾へ追加する。
    /// </summary>
    private async Task LoadAndAppendNewFlacFilesAsync(
        IReadOnlyList<string> flacPaths,
        string sourceLabel,
        CancellationToken cancellationToken)
    {
        if (_flacTagService is null)
        {
            return;
        }

        var existingPaths = new HashSet<string>(
            Tracks.Select(t => NormalizeFilePath(t.FilePath)),
            StringComparer.OrdinalIgnoreCase);

        var pathsToLoad = new List<string>(flacPaths.Count);
        var preFilteredDuplicateCount = 0;

        foreach (var flacPath in flacPaths)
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

        StatusMessage = AppendLoadingStatusMessage;
        var loadResult = pathsToLoad.Count > 0
            ? await _flacTagService.LoadTracksFromFilesAsync(pathsToLoad, cancellationToken)
            : new TrackLoadResult();

        AppendTracks(loadResult, sourceLabel, preFilteredDuplicateCount);
    }

    /// <summary>
    /// 現在のトラック一覧を新しい読み込み結果で置き換える。
    /// </summary>
    private void ReplaceTracks(TrackLoadResult result, string sourceDescription)
    {
        ClearTracks();

        var existingPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var track in result.Tracks)
        {
            if (!existingPaths.Add(NormalizeFilePath(track.FilePath)))
            {
                continue;
            }

            var item = new TrackItemViewModel(track, CustomTagCatalog);
            AttachTrack(item);
            Tracks.Add(item);
        }

        CurrentSourcePath = sourceDescription;

        OnPropertyChanged(nameof(HasTracks));
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        SearchReplace.RefreshResults(notifyFilter: false);
        SyncDisplayedTracks();
        var firstTrack = DisplayedTracks.FirstOrDefault();
        SelectedTrack = firstTrack;
        ReplaceSelectedTracks(firstTrack is not null ? [firstTrack] : []);
        RefreshDirtyState();

        StatusMessage = BuildLoadStatusMessage(result);
    }

    /// <summary>
    /// 現在のトラック一覧の末尾へ、重複ファイルを除外して新しい読み込み結果を追加する。
    /// </summary>
    private void AppendTracks(
        TrackLoadResult result,
        string sourceDescription,
        int preFilteredDuplicateCount = 0)
    {
        var wasEmpty = Tracks.Count == 0;
        var existingPaths = new HashSet<string>(
            Tracks.Select(t => NormalizeFilePath(t.FilePath)),
            StringComparer.OrdinalIgnoreCase);

        var addedCount = 0;
        var skippedDuplicateCount = preFilteredDuplicateCount;

        foreach (var track in result.Tracks)
        {
            var normalizedPath = NormalizeFilePath(track.FilePath);
            if (!existingPaths.Add(normalizedPath))
            {
                skippedDuplicateCount++;
                continue;
            }

            var item = new TrackItemViewModel(track, CustomTagCatalog);
            AttachTrack(item);
            Tracks.Add(item);
            addedCount++;
        }

        if (addedCount > 0)
        {
            CurrentSourcePath = ResolveAppendedSourcePath(wasEmpty, CurrentSourcePath, sourceDescription, Tracks.Count);
        }

        OnPropertyChanged(nameof(HasTracks));
        SearchReplace.RefreshTargetOptions(refreshResultsIfSelectionChanged: false);
        SearchReplace.RefreshResults(notifyFilter: false);
        SyncDisplayedTracks();

        if (SelectedTrack is null)
        {
            var firstTrack = DisplayedTracks.FirstOrDefault();
            SelectedTrack = firstTrack;
            ReplaceSelectedTracks(firstTrack is not null ? [firstTrack] : []);
        }

        RefreshDirtyState();
        StatusMessage = BuildAppendStatusMessage(addedCount, skippedDuplicateCount, result.Errors.Count);
    }

    /// <summary>
    /// ドロップされた非FLACの変換対象メディア群を FLAC 変換ダイアログへ引き渡し、変換完了時は自動追加する。
    /// </summary>
    private async Task HandleDroppedConvertibleMediaAsync(
        IReadOnlyList<ConvertibleMediaItem> convertibleItems,
        bool hadFlacFiles)
    {
        LastDroppedConvertibleItems = convertibleItems;
        var previousStatusMessage = StatusMessage;

        await OpenFlacConversionCoreAsync(
            initialItems: convertibleItems,
            launchedFromDrop: true,
            hadFlacFilesFromDrop: hadFlacFiles,
            previousDropStatusMessage: previousStatusMessage);
    }

    private void ClearTracks()
    {
        AudioPlayer.ResetForTracksCleared();
        ReplaceSelectedTracks([]);
        SelectedTrack = null;
        DisplayedTracks.Clear();

        foreach (var item in Tracks)
        {
            DetachTrack(item);
            item.Dispose();
        }

        Tracks.Clear();
        DirtyTrackCount = 0;
        OnPropertyChanged(nameof(HasTracks));
        OnPropertyChanged(nameof(HasDisplayedTracks));
        OnPropertyChanged(nameof(IsFilterEmpty));
        OnPropertyChanged(nameof(TrackCountText));
        Grouping.NotifyTracksChanged();
    }

    private static string NormalizeFilePath(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(filePath);
        }
        catch
        {
            return filePath;
        }
    }

    private static string BuildFileSelectionSourceLabel(IReadOnlyList<string> filePaths)
    {
        return filePaths.Count == 1
            ? filePaths[0]
            : $"{Path.GetDirectoryName(filePaths[0])} ({filePaths.Count} ファイル選択)";
    }

    private static string BuildDropSourceLabel(
        IReadOnlyList<string> validSourcePaths,
        IReadOnlyList<string> flacFilePaths)
    {
        if (validSourcePaths.Count == 1)
        {
            return validSourcePaths[0];
        }

        if (validSourcePaths.Count > 1)
        {
            var firstParent = Path.GetDirectoryName(validSourcePaths[0]);
            if (!string.IsNullOrWhiteSpace(firstParent)
                && validSourcePaths.All(p => string.Equals(Path.GetDirectoryName(p), firstParent, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{firstParent} ({validSourcePaths.Count} 項目)";
            }

            return $"複数ソース（{validSourcePaths.Count} 項目）";
        }

        return flacFilePaths.Count > 0
            ? BuildFileSelectionSourceLabel(flacFilePaths)
            : string.Empty;
    }

    private static string ResolveAppendedSourcePath(
        bool wasEmpty,
        string currentSourcePath,
        string newSourceDescription,
        int totalTrackCount)
    {
        if (wasEmpty || string.IsNullOrWhiteSpace(currentSourcePath))
        {
            return newSourceDescription;
        }

        if (string.Equals(currentSourcePath, newSourceDescription, StringComparison.OrdinalIgnoreCase))
        {
            return currentSourcePath;
        }

        return $"複数ソース（合計 {totalTrackCount} 件）";
    }

    private static string BuildLoadStatusMessage(TrackLoadResult result)
    {
        if (result.Tracks.Count == 0 && result.Errors.Count == 0)
        {
            return "FLACファイルが見つかりませんでした";
        }

        if (result.Errors.Count > 0)
        {
            return $"{result.Tracks.Count} 件読み込み完了（{result.Errors.Count} 件エラー）";
        }

        return $"{result.Tracks.Count} 件のFLACファイルを読み込みました";
    }

    private static string BuildAppendStatusMessage(int addedCount, int skippedDuplicateCount, int errorCount)
    {
        if (addedCount == 0 && skippedDuplicateCount == 0 && errorCount == 0)
        {
            return AppendNoTargetFlacStatusMessage;
        }

        var notes = new List<string>(2);
        if (skippedDuplicateCount > 0)
        {
            notes.Add($"重複 {skippedDuplicateCount} 件スキップ");
        }

        if (errorCount > 0)
        {
            notes.Add($"{errorCount} 件エラー");
        }

        if (addedCount == 0)
        {
            if (skippedDuplicateCount > 0 && errorCount == 0)
            {
                return $"選択されたファイルはすべて読み込み済みです（重複 {skippedDuplicateCount} 件スキップ）";
            }

            return $"追加されたFLACファイルはありません（{string.Join("・", notes)}）";
        }

        if (notes.Count > 0)
        {
            return $"{addedCount} 件のFLACファイルを追加しました（{string.Join("・", notes)}）";
        }

        return $"{addedCount} 件のFLACファイルを追加しました";
    }

    private static string BuildSaveStatusMessage(TrackSaveResult result)
    {
        if (result.Errors.Count > 0)
        {
            var firstError = result.Errors[0].Message;
            return $"{result.SavedTracks.Count} 件保存完了（{result.Errors.Count} 件エラー: {firstError}）";
        }

        return $"{result.SavedTracks.Count} 件のFLACファイルを保存しました";
    }
}
