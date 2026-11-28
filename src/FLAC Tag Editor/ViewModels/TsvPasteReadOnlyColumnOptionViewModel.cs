using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// TSV 貼り付け時の読み取り専用列の扱い選択肢 1 件分の ViewModel。
/// </summary>
public sealed partial class TsvPasteReadOnlyColumnOptionViewModel : ViewModelBase
{
    private readonly Action<TsvPasteReadOnlyColumnOptionViewModel> _onSelected;
    private bool _isUpdatingSilently;

    [ObservableProperty]
    private bool _isSelected;

    public TsvPasteReadOnlyColumnOptionViewModel(
        TsvPasteReadOnlyColumnModeDefinition definition,
        Action<TsvPasteReadOnlyColumnOptionViewModel> onSelected)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _onSelected = onSelected ?? throw new ArgumentNullException(nameof(onSelected));
    }

    public TsvPasteReadOnlyColumnModeDefinition Definition { get; }

    public TsvPasteReadOnlyColumnMode Mode => Definition.Mode;

    public string Key => Definition.Key;

    public string DisplayName => Definition.DisplayName;

    public string ShortDisplayName => Definition.ShortDisplayName;

    public string Description => Definition.Description;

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
