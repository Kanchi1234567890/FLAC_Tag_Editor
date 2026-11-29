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
    private const string AddArtworkDialogTitle = "追加するアートワーク画像を選択";
    private const string ReplaceArtworkDialogTitle = "差し替えるアートワーク画像を選択";
    private const string DefaultArtworkLoadingMessage = "アートワークを読み込み中...";
    private const string DropArtworkLoadingMessage = "ドロップされたアートワークを取得中...";

    [RelayCommand(CanExecute = nameof(CanEditArtwork))]
    private async Task AddArtworkAsync()
    {
        var targets = GetSelectedTracksSnapshot();
        if (_fileDialogService is null || _artworkService is null || targets.Count == 0)
        {
            return;
        }

        var imagePaths = await _fileDialogService.OpenImageFilesAsync(AddArtworkDialogTitle);
        if (imagePaths.Count == 0)
        {
            return;
        }

        await AddArtworksFromFilesCoreAsync(targets, imagePaths);
    }

    [RelayCommand(CanExecute = nameof(CanEditSingleArtworkSlot))]
    private async Task ReplaceArtworkAsync()
    {
        if (_fileDialogService is null || _artworkService is null || HasMultipleSelectedTracks)
        {
            return;
        }

        var target = SelectedTrack;
        if (target is null || !target.HasSelectedArtwork)
        {
            return;
        }

        var imagePath = await _fileDialogService.OpenImageFileAsync(ReplaceArtworkDialogTitle);
        if (string.IsNullOrWhiteSpace(imagePath))
        {
            return;
        }

        await ReplaceSingleArtworkCoreAsync(
            target,
            ct => _artworkService.LoadFromFileAsync(imagePath, ct),
            DefaultArtworkLoadingMessage);
    }

    [RelayCommand(CanExecute = nameof(CanEditSingleArtworkSlot))]
    private void RemoveSelectedArtwork()
    {
        if (HasMultipleSelectedTracks || SelectedTrack is not { } target)
        {
            return;
        }

        if (!target.RemoveSelectedArtwork())
        {
            return;
        }

        RefreshDirtyState();
        StatusMessage = $"{target.FileName} のアートワークを 1 枚削除しました（残り {target.ArtworkCount} 枚・未保存）";
    }

    [RelayCommand(CanExecute = nameof(CanClearAllArtworks))]
    private void ClearAllArtworks()
    {
        var targets = GetSelectedTracksSnapshot();
        var removableTargets = targets.Where(t => t.HasArtworkData).ToList();
        if (removableTargets.Count == 0)
        {
            return;
        }

        RunBatchTrackUpdate(() =>
        {
            foreach (var target in removableTargets)
            {
                target.ClearArtworks();
            }
        });

        RefreshDirtyState();
        var skippedCount = targets.Count - removableTargets.Count;
        if (targets.Count == 1)
        {
            StatusMessage = $"{removableTargets[0].FileName} のアートワークをすべて削除しました（未保存）";
        }
        else if (skippedCount > 0)
        {
            StatusMessage = $"{removableTargets.Count} 件のトラックからアートワークを全削除しました（アートワークなし {skippedCount} 件・未保存）";
        }
        else
        {
            StatusMessage = $"{removableTargets.Count} 件のトラックからアートワークを全削除しました（未保存）";
        }
    }

    [RelayCommand(CanExecute = nameof(CanSyncArtworksToSelection))]
    private void SyncArtworksToSelection()
    {
        var targets = GetSelectedTracksSnapshot();
        if (targets.Count <= 1 || SelectedTrack is not { } sourceTrack || !targets.Contains(sourceTrack))
        {
            return;
        }

        var snapshot = sourceTrack.GetEditedArtworksSnapshot();
        var updatedCount = 0;

        RunBatchTrackUpdate(() =>
        {
            foreach (var target in targets)
            {
                if (ReferenceEquals(target, sourceTrack) || sourceTrack.HasSameArtworkAs(target))
                {
                    continue;
                }

                target.ReplaceAllArtworks(snapshot);
                updatedCount++;
            }
        });

        RefreshDirtyState();
        if (updatedCount == 0)
        {
            StatusMessage = $"選択中の {targets.Count} 件はすでに同じアートワーク構成です";
        }
        else if (snapshot.Count == 0)
        {
            StatusMessage = $"{updatedCount} 件のトラックのアートワーク構成を「なし」に同期しました（未保存）";
        }
        else
        {
            StatusMessage = $"{updatedCount} 件のトラックへアートワーク構成（{snapshot.Count} 枚）を同期しました（未保存）";
        }
    }

    [RelayCommand(CanExecute = nameof(CanSelectPreviousArtwork))]
    private void SelectPreviousArtwork()
    {
        SelectedTrack?.SelectPreviousArtwork();
        NotifyArtworkCommandStates();
    }

    [RelayCommand(CanExecute = nameof(CanSelectNextArtwork))]
    private void SelectNextArtwork()
    {
        SelectedTrack?.SelectNextArtwork();
        NotifyArtworkCommandStates();
    }

    [RelayCommand(CanExecute = nameof(CanMoveArtworkLeft))]
    private void MoveArtworkLeft() => MoveSelectedArtworkCore(-1, "前");

    [RelayCommand(CanExecute = nameof(CanMoveArtworkRight))]
    private void MoveArtworkRight() => MoveSelectedArtworkCore(1, "後ろ");

    [RelayCommand(CanExecute = nameof(CanEditArtwork))]
    private async Task DropArtworkAsync(ArtworkDropPayload? payload)
    {
        var targets = GetSelectedTracksSnapshot();
        if (_artworkService is null || targets.Count == 0)
        {
            return;
        }

        if (payload is null || !payload.HasAnyData)
        {
            StatusMessage = "ドロップされたデータから画像を取得できませんでした";
            return;
        }

        await AddSingleArtworkCoreAsync(
            targets,
            ct => _artworkService.ResolveFromDropAsync(payload, ct),
            targets.Count == 1
                ? DropArtworkLoadingMessage
                : $"ドロップされたアートワークを取得中（対象 {targets.Count} 件）...");
    }

    private void MoveSelectedArtworkCore(int delta, string directionLabel)
    {
        if (HasMultipleSelectedTracks || SelectedTrack is not { } target)
        {
            return;
        }

        if (!target.MoveSelectedArtwork(delta))
        {
            return;
        }

        RefreshDirtyState();
        StatusMessage = $"{target.FileName} のアートワーク順序を{directionLabel}へ移動しました（{target.SelectedArtworkPositionText}・未保存）";
    }

    private async Task AddSingleArtworkCoreAsync(
        IReadOnlyList<TrackItemViewModel> targets,
        Func<CancellationToken, Task<ArtworkImage>> fetchOperation,
        string progressMessage)
    {
        await RunArtworkOperationAsync(progressMessage, async cancellationToken =>
        {
            var artwork = await fetchOperation(cancellationToken);
            RunBatchTrackUpdate(() =>
            {
                foreach (var target in targets)
                {
                    target.AddArtwork(artwork.Data, artwork.MimeType);
                }
            });

            RefreshDirtyState();
            StatusMessage = BuildArtworkAppliedMessage(targets, artwork, isReplace: false);
        });
    }

    private async Task AddArtworksFromFilesCoreAsync(
        IReadOnlyList<TrackItemViewModel> targets,
        IReadOnlyList<string> imagePaths)
    {
        if (_artworkService is null)
        {
            return;
        }

        var progressMessage = targets.Count == 1
            ? DefaultArtworkLoadingMessage
            : $"{targets.Count} 件のトラック用アートワークを読み込み中...";

        await RunArtworkOperationAsync(progressMessage, async cancellationToken =>
        {
            var loadedImages = new List<ArtworkImage>(imagePaths.Count);
            var errors = new List<string>();

            foreach (var imagePath in imagePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    loadedImages.Add(await _artworkService.LoadFromFileAsync(imagePath, cancellationToken));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors.Add($"{Path.GetFileName(imagePath)}: {ex.Message}");
                }
            }

            if (loadedImages.Count == 0)
            {
                StatusMessage = errors.Count > 0
                    ? $"アートワーク取得エラー: {errors[0]}"
                    : "有効なアートワーク画像を読み込めませんでした";
                return;
            }

            RunBatchTrackUpdate(() =>
            {
                foreach (var target in targets)
                {
                    foreach (var image in loadedImages)
                    {
                        target.AddArtwork(image.Data, image.MimeType);
                    }
                }
            });

            RefreshDirtyState();
            StatusMessage = loadedImages.Count == 1 && errors.Count == 0
                ? BuildArtworkAppliedMessage(targets, loadedImages[0], isReplace: false)
                : BuildMultiArtworkAddedMessage(targets, loadedImages.Count, errors.Count);
        });
    }

    private async Task ReplaceSingleArtworkCoreAsync(
        TrackItemViewModel target,
        Func<CancellationToken, Task<ArtworkImage>> fetchOperation,
        string progressMessage)
    {
        await RunArtworkOperationAsync(progressMessage, async cancellationToken =>
        {
            var artwork = await fetchOperation(cancellationToken);
            target.ReplaceSelectedArtwork(artwork.Data, artwork.MimeType);
            RefreshDirtyState();
            StatusMessage = BuildArtworkAppliedMessage([target], artwork, isReplace: true);
        });
    }

    private async Task RunArtworkOperationAsync(
        string progressMessage,
        Func<CancellationToken, Task> operation)
    {
        _artworkCts?.Cancel();
        _artworkCts?.Dispose();
        _artworkCts = new CancellationTokenSource();
        var cancellationToken = _artworkCts.Token;

        IsArtworkLoading = true;
        StatusMessage = progressMessage;

        try
        {
            await operation(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "アートワーク取得をキャンセルしました";
        }
        catch (Exception ex)
        {
            StatusMessage = $"アートワーク取得エラー: {ex.Message}";
        }
        finally
        {
            IsArtworkLoading = false;
        }
    }

    private void NotifyArtworkCommandStates()
    {
        AddArtworkCommand.NotifyCanExecuteChanged();
        ReplaceArtworkCommand.NotifyCanExecuteChanged();
        RemoveSelectedArtworkCommand.NotifyCanExecuteChanged();
        ClearAllArtworksCommand.NotifyCanExecuteChanged();
        SyncArtworksToSelectionCommand.NotifyCanExecuteChanged();
        DropArtworkCommand.NotifyCanExecuteChanged();
        SelectPreviousArtworkCommand.NotifyCanExecuteChanged();
        SelectNextArtworkCommand.NotifyCanExecuteChanged();
        MoveArtworkLeftCommand.NotifyCanExecuteChanged();
        MoveArtworkRightCommand.NotifyCanExecuteChanged();
    }

    private static string BuildArtworkAppliedMessage(
        IReadOnlyList<TrackItemViewModel> targets,
        ArtworkImage artwork,
        bool isReplace)
    {
        var targetPrefix = targets.Count == 1
            ? $"{targets[0].FileName} に"
            : $"{targets.Count} 件のトラックに";

        var actionText = isReplace ? "アートワークを差し替えました" : "アートワークを追加しました";

        if (artwork.WasConverted && !string.IsNullOrWhiteSpace(artwork.OriginalFormatName))
        {
            return $"{targetPrefix}{actionText}（{artwork.OriginalFormatName} → {artwork.MimeType} に変換・未保存）";
        }

        return $"{targetPrefix}{actionText}（{artwork.MimeType}・未保存）";
    }

    private static string BuildMultiArtworkAddedMessage(
        IReadOnlyList<TrackItemViewModel> targets,
        int addedImageCount,
        int errorCount)
    {
        var targetPrefix = targets.Count == 1
            ? $"{targets[0].FileName} に"
            : $"{targets.Count} 件のトラックに";

        if (errorCount > 0)
        {
            return $"{targetPrefix}アートワークを {addedImageCount} 枚追加しました（{errorCount} 件エラー・未保存）";
        }

        return $"{targetPrefix}アートワークを {addedImageCount} 枚追加しました（未保存）";
    }
}
