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

    public TrackGridGroupingOptionViewModel(
        TrackGridGroupingDefinition definition,
        Action<TrackGridGroupingOptionViewModel> onSelected)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _onSelected = onSelected ?? throw new ArgumentNullException(nameof(onSelected));
    }

    public TrackGridGroupingDefinition Definition { get; }

    public TrackGridGroupingKey GroupingKey => Definition.GroupingKey;

    public string Key => Definition.Key;

    public string DisplayName => Definition.DisplayName;

    public string EmptyGroupLabel => Definition.EmptyGroupLabel;

    public bool IsCustomTag => Definition.IsCustomTag;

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
