using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

public sealed partial class TrackItemViewModel
{
    private const string ArtworkMark = "■";

    private bool _allowNullSelectedArtwork;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedArtwork))]
    [NotifyPropertyChangedFor(nameof(HasArtwork))]
    [NotifyPropertyChangedFor(nameof(ArtworkInfoDisplay))]
    [NotifyPropertyChangedFor(nameof(SelectedArtworkIndex))]
    [NotifyPropertyChangedFor(nameof(SelectedArtworkPositionText))]
    [NotifyPropertyChangedFor(nameof(CanSelectPreviousArtwork))]
    [NotifyPropertyChangedFor(nameof(CanSelectNextArtwork))]
    [NotifyPropertyChangedFor(nameof(CanMoveSelectedArtworkLeft))]
    [NotifyPropertyChangedFor(nameof(CanMoveSelectedArtworkRight))]
    private ArtworkItemViewModel? _selectedArtwork;

    public ObservableCollection<ArtworkItemViewModel> Artworks { get; } = new();

    public int ArtworkCount => Artworks.Count;

    public bool HasArtworkData => Artworks.Count > 0;

    public bool HasMultipleArtworks => Artworks.Count > 1;

    public string ArtworkIndicator => Artworks.Count switch
    {
        0 => string.Empty,
        1 => ArtworkMark,
        _ => $"{ArtworkMark} {Artworks.Count}"
    };

    public string ArtworkToolTipText => Artworks.Count > 0
        ? $"アートワーク設定済み（{Artworks.Count} 枚）"
        : string.Empty;

    public bool HasSelectedArtwork => SelectedArtwork is not null;

    public bool HasArtwork => SelectedArtwork?.HasPreviewBitmap ?? false;

    public string ArtworkInfoDisplay => SelectedArtwork?.InfoDisplay ?? "アートワークなし";

    public int SelectedArtworkIndex => SelectedArtwork is not null ? Artworks.IndexOf(SelectedArtwork) : -1;

    public string SelectedArtworkPositionText => SelectedArtworkIndex >= 0
        ? $"{SelectedArtworkIndex + 1} / {Artworks.Count}"
        : string.Empty;

    public bool CanSelectPreviousArtwork => SelectedArtworkIndex > 0;

    public bool CanSelectNextArtwork => SelectedArtworkIndex >= 0 && SelectedArtworkIndex < Artworks.Count - 1;

    public bool CanMoveSelectedArtworkLeft => SelectedArtworkIndex > 0;

    public bool CanMoveSelectedArtworkRight => SelectedArtworkIndex >= 0 && SelectedArtworkIndex < Artworks.Count - 1;

    /// <summary>
    /// 末尾へ新しいアートワークを追加する（未保存状態となる）。
    /// </summary>
    public ArtworkItemViewModel? AddArtwork(
        byte[] data,
        string mimeType,
        ArtworkPictureType? pictureType = null,
        string description = "",
        bool selectAdded = true)
    {
        if (_disposed)
        {
            return null;
        }

        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            throw new ArgumentException("アートワーク画像データが空です。", nameof(data));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(mimeType);

        var resolvedType = pictureType ?? ArtworkPictureTypeCatalog.ResolveDefaultNextType(Artworks.Select(a => a.PictureType));
        var item = new ArtworkItemViewModel(data, mimeType, resolvedType, description, OnArtworkItemChanged);
        Artworks.Add(item);

        if (selectAdded || SelectedArtwork is null)
        {
            SelectedArtwork = item;
        }

        NotifyArtworkCollectionStateChanged();
        RecalculateDirtyState();
        return item;
    }

    /// <summary>
    /// 現在選択中のアートワークの画像を差し替える（0枚の場合は新規追加）。
    /// </summary>
    public void ReplaceSelectedArtwork(byte[] data, string mimeType)
    {
        if (_disposed)
        {
            return;
        }

        if (SelectedArtwork is null)
        {
            AddArtwork(data, mimeType);
            return;
        }

        SelectedArtwork.ReplaceImage(data, mimeType);
    }

    /// <summary>
    /// 現在選択中のアートワーク1枚を削除する。
    /// </summary>
    public bool RemoveSelectedArtwork()
    {
        if (_disposed || SelectedArtwork is null)
        {
            return false;
        }

        var target = SelectedArtwork;
        var index = Artworks.IndexOf(target);
        if (index < 0)
        {
            return false;
        }

        _allowNullSelectedArtwork = true;
        try
        {
            Artworks.RemoveAt(index);
            SelectedArtwork = Artworks.Count > 0
                ? Artworks[Math.Min(index, Artworks.Count - 1)]
                : null;
        }
        finally
        {
            _allowNullSelectedArtwork = false;
        }

        NotifyArtworkCollectionStateChanged();
        target.Dispose();
        RecalculateDirtyState();
        return true;
    }

    /// <summary>
    /// すべてのアートワークを削除する（未保存状態となる）。
    /// </summary>
    public bool ClearArtworks()
    {
        if (_disposed || Artworks.Count == 0)
        {
            return false;
        }

        var previousItems = Artworks.ToList();
        _allowNullSelectedArtwork = true;
        try
        {
            SelectedArtwork = null;
            Artworks.Clear();
        }
        finally
        {
            _allowNullSelectedArtwork = false;
        }

        NotifyArtworkCollectionStateChanged();
        DisposeArtworks(previousItems);
        RecalculateDirtyState();
        return true;
    }

    /// <summary>
    /// アートワーク一覧を指定されたスナップショットで丸ごと置き換える（複数トラック同期用）。
    /// </summary>
    public void ReplaceAllArtworks(IReadOnlyList<FlacArtwork> artworks)
    {
        if (_disposed)
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(artworks);

        var previousItems = Artworks.ToList();
        _allowNullSelectedArtwork = true;
        try
        {
            PopulateArtworksCore(artworks);
        }
        finally
        {
            _allowNullSelectedArtwork = false;
        }

        NotifyArtworkCollectionStateChanged();
        DisposeArtworks(previousItems);
        RecalculateDirtyState();
    }

    /// <summary>
    /// 現在選択中のアートワークの並び順を前後へ移動する。
    /// </summary>
    public bool MoveSelectedArtwork(int delta)
    {
        if (_disposed || delta == 0 || SelectedArtwork is null)
        {
            return false;
        }

        var currentIndex = Artworks.IndexOf(SelectedArtwork);
        if (currentIndex < 0)
        {
            return false;
        }

        var targetIndex = currentIndex + delta;
        if (targetIndex < 0 || targetIndex >= Artworks.Count)
        {
            return false;
        }

        var item = SelectedArtwork;
        _allowNullSelectedArtwork = true;
        try
        {
            Artworks.Move(currentIndex, targetIndex);
            SelectedArtwork = item;
        }
        finally
        {
            _allowNullSelectedArtwork = false;
        }

        NotifyArtworkCollectionStateChanged();
        RecalculateDirtyState();
        return true;
    }

    public void SelectPreviousArtwork()
    {
        if (!CanSelectPreviousArtwork)
        {
            return;
        }

        SelectedArtwork = Artworks[SelectedArtworkIndex - 1];
    }

    public void SelectNextArtwork()
    {
        if (!CanSelectNextArtwork)
        {
            return;
        }

        SelectedArtwork = Artworks[SelectedArtworkIndex + 1];
    }

    /// <summary>
    /// 現在編集中のアートワーク一覧をモデルスナップショットとして取得する。
    /// </summary>
    public IReadOnlyList<FlacArtwork> GetEditedArtworksSnapshot()
    {
        if (Artworks.Count == 0)
        {
            return [];
        }

        return Artworks.Select(item => item.ToModel()).ToList();
    }

    /// <summary>
    /// 指定トラックと現在編集中のアートワーク構成（枚数・順序・種別・説明・画像データ）が同一かどうかを判定する（Bitmap デコードなし）。
    /// </summary>
    public bool HasSameArtworkAs(TrackItemViewModel? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Artworks.Count != other.Artworks.Count)
        {
            return false;
        }

        for (var i = 0; i < Artworks.Count; i++)
        {
            if (!Artworks[i].ContentEquals(other.Artworks[i]))
            {
                return false;
            }
        }

        return true;
    }

    partial void OnSelectedArtworkChanged(ArtworkItemViewModel? oldValue, ArtworkItemViewModel? newValue)
    {
        if (_allowNullSelectedArtwork || _isUpdatingFields || _disposed)
        {
            return;
        }

        // DataContext 切替時などに ListBox から null または他トラックの要素が書き戻された場合は現在の有効要素を維持
        if (Artworks.Count > 0 && (newValue is null || !Artworks.Contains(newValue)))
        {
            SelectedArtwork = oldValue is not null && Artworks.Contains(oldValue)
                ? oldValue
                : Artworks[0];
        }
    }

    private void PopulateArtworksCore(IReadOnlyList<FlacArtwork> artworks)
    {
        SelectedArtwork = null;
        Artworks.Clear();

        foreach (var artwork in artworks)
        {
            if (artwork?.Data is null || artwork.Data.Length == 0)
            {
                continue;
            }

            Artworks.Add(new ArtworkItemViewModel(
                artwork.Data,
                artwork.MimeType,
                artwork.Type,
                artwork.Description,
                OnArtworkItemChanged));
        }

        SelectedArtwork = Artworks.FirstOrDefault();
    }

    private void ClearAndDisposeArtworks()
    {
        var items = Artworks.ToList();
        _allowNullSelectedArtwork = true;
        try
        {
            SelectedArtwork = null;
            Artworks.Clear();
        }
        finally
        {
            _allowNullSelectedArtwork = false;
        }

        DisposeArtworks(items);
    }

    private void OnArtworkItemChanged()
    {
        if (_isUpdatingFields || _disposed)
        {
            return;
        }

        NotifySelectedArtworkPreviewChanged();
        RecalculateDirtyState();
    }

    private void NotifyArtworkCollectionStateChanged()
    {
        OnPropertyChanged(nameof(ArtworkCount));
        OnPropertyChanged(nameof(HasArtworkData));
        OnPropertyChanged(nameof(HasMultipleArtworks));
        OnPropertyChanged(nameof(ArtworkIndicator));
        OnPropertyChanged(nameof(ArtworkToolTipText));
        NotifySelectedArtworkPreviewChanged();
    }

    private void NotifySelectedArtworkPreviewChanged()
    {
        OnPropertyChanged(nameof(HasSelectedArtwork));
        OnPropertyChanged(nameof(HasArtwork));
        OnPropertyChanged(nameof(ArtworkInfoDisplay));
        OnPropertyChanged(nameof(SelectedArtworkIndex));
        OnPropertyChanged(nameof(SelectedArtworkPositionText));
        OnPropertyChanged(nameof(CanSelectPreviousArtwork));
        OnPropertyChanged(nameof(CanSelectNextArtwork));
        OnPropertyChanged(nameof(CanMoveSelectedArtworkLeft));
        OnPropertyChanged(nameof(CanMoveSelectedArtworkRight));
    }

    private bool HasArtworkChanges()
    {
        if (Artworks.Count != _originalTrack.Artworks.Count)
        {
            return true;
        }

        for (var i = 0; i < Artworks.Count; i++)
        {
            if (!Artworks[i].MatchesModel(_originalTrack.Artworks[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static void DisposeArtworks(IEnumerable<ArtworkItemViewModel> items)
    {
        foreach (var item in items)
        {
            item.Dispose();
        }
    }
}
