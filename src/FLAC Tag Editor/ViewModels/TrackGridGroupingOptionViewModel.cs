using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// トラック一覧 DataGrid のグループ化選択肢 1 件分の ViewModel。
/// </summary>
public sealed partial class TrackGridGroupingOptionViewModel : ViewModelBase
{
    private readonly Action<TrackGridGroupingOptionViewModel> _onSelected;
    private bool _isUpdatingSilently;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private string _displayName;

    [ObservableProperty]
    private string _emptyGroupLabel;

    public TrackGridGroupingOptionViewModel(
        TrackGridGroupingDefinition definition,
        Action<TrackGridGroupingOptionViewModel> onSelected)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _onSelected = onSelected ?? throw new ArgumentNullException(nameof(onSelected));
        _displayName = definition.DisplayName;
        _emptyGroupLabel = definition.EmptyGroupLabel;
    }

    public TrackGridGroupingDefinition Definition { get; private set; }

    public TrackGridGroupingKey GroupingKey => Definition.GroupingKey;

    public string Key => Definition.Key;

    public string? CustomTagKey => Definition.CustomTagKey;

    public bool IsCustomTag => Definition.IsCustomTag;

    /// <summary>
    /// 独自タグ定義のラベルやキー表記変更に追従してメタデータを更新する。
    /// </summary>
    internal bool UpdateDefinition(TrackGridGroupingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (Definition == definition)
        {
            return false;
        }

        Definition = definition;
        DisplayName = definition.DisplayName;
        EmptyGroupLabel = definition.EmptyGroupLabel;
        OnPropertyChanged(nameof(Definition));
        OnPropertyChanged(nameof(GroupingKey));
        OnPropertyChanged(nameof(Key));
        OnPropertyChanged(nameof(CustomTagKey));
        return true;
    }

    public void SetSelectedSilently(bool isSelected)
    {
        _isUpdatingSilently = true;
        try
        {
            IsSelected = isSelected;
        }
        finally
        {
            _isUpdatingSilently = false;
        }
    }

    [RelayCommand]
    private void Select()
    {
        _onSelected(this);
    }

    partial void OnIsSelectedChanged(bool value)
    {
        if (_isUpdatingSilently || !value)
        {
            return;
        }

        _onSelected(this);
    }
}
