using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// DataGrid への TSV 貼り付け動作オプションの状態管理と <c>settings.toml</c> 永続化を担う ViewModel。
/// </summary>
public sealed partial class TsvPasteSettingsViewModel : ViewModelBase, IDisposable
{
    private const int SaveDebounceMilliseconds = 250;

    private readonly IAppSettingsService? _appSettingsService;
    private readonly Action<string>? _reportStatus;
    private readonly AsyncSaveCoordinator<string> _saveCoordinator;
    private readonly List<TsvPasteReadOnlyColumnOptionViewModel> _readOnlyColumnOptions;
    private readonly Dictionary<TsvPasteReadOnlyColumnMode, TsvPasteReadOnlyColumnOptionViewModel> _optionsByMode;

    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReadOnlyColumnMode))]
    private TsvPasteReadOnlyColumnOptionViewModel _selectedReadOnlyColumnOption;

    public TsvPasteSettingsViewModel(
        IAppSettingsService? appSettingsService = null,
        Action<string>? reportStatus = null)
    {
        _appSettingsService = appSettingsService;
        _reportStatus = reportStatus;
        _saveCoordinator = new AsyncSaveCoordinator<string>(
            appSettingsService is null
                ? null
                : (modeSettingKey, ct) => appSettingsService.UpdateAsync(settings =>
                {
                    settings.TrackGrid ??= TrackGridSettings.CreateDefault();
                    settings.TrackGrid.TsvPasteReadOnlyColumnMode = modeSettingKey;
                }, ct),
            SaveDebounceMilliseconds,
            reportStatus);

        _readOnlyColumnOptions = TsvPasteReadOnlyColumnModeExtensions.AllDefinitions
            .Select(def => new TsvPasteReadOnlyColumnOptionViewModel(def, OnOptionSelectedByUser))
            .ToList();

        _optionsByMode = _readOnlyColumnOptions.ToDictionary(opt => opt.Mode);
        _selectedReadOnlyColumnOption = _optionsByMode[TsvPasteReadOnlyColumnModeExtensions.DefaultMode];
        _selectedReadOnlyColumnOption.SetSelectedSilently(true);
    }

    /// <summary>
    /// 読み取り専用列の扱いに関する選択肢一覧。
    /// </summary>
    public IReadOnlyList<TsvPasteReadOnlyColumnOptionViewModel> ReadOnlyColumnOptions => _readOnlyColumnOptions;

    /// <summary>
    /// 現在選択されている読み取り専用列の扱いモード。
    /// </summary>
    public TsvPasteReadOnlyColumnMode ReadOnlyColumnMode => SelectedReadOnlyColumnOption.Mode;

    /// <summary>
    /// 起動時に <c>settings.toml</c> から TSV 貼り付け設定を読み込んで復元する。
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _appSettingsService is null)
        {
            return;
        }

        try
        {
            var loadResult = await _appSettingsService.LoadAsync(cancellationToken);
            if (_disposed)
            {
                return;
            }

            if (loadResult.HasLoadError)
            {
                ApplySelectionSilently(TsvPasteReadOnlyColumnModeExtensions.DefaultMode);
                return;
            }

            var savedKey = loadResult.Settings.TrackGrid?.TsvPasteReadOnlyColumnMode;
            if (TsvPasteReadOnlyColumnModeExtensions.TryParseSettingKey(savedKey, out var parsedMode)
                && _optionsByMode.ContainsKey(parsedMode))
            {
                ApplySelectionSilently(parsedMode);
            }
            else
            {
                ApplySelectionSilently(TsvPasteReadOnlyColumnModeExtensions.DefaultMode);
            }
        }
        catch (OperationCanceledException)
        {
            // 終了時キャンセルは無視
        }
        catch
        {
            ApplySelectionSilently(TsvPasteReadOnlyColumnModeExtensions.DefaultMode);
        }
    }

    /// <summary>
    /// 指定されたモードへ切り替え、設定ファイルの保存を予約する。
    /// </summary>
    public void SetReadOnlyColumnMode(TsvPasteReadOnlyColumnMode mode)
    {
        if (_disposed || !_optionsByMode.TryGetValue(mode, out var option))
        {
            return;
        }

        OnOptionSelectedByUser(option);
    }

    /// <summary>
    /// アプリ終了前に、未完了の設定保存を同期的にフラッシュする。
    /// </summary>
    public void FlushPendingSaveSync()
    {
        _saveCoordinator.FlushSync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _saveCoordinator.Dispose();
        _disposed = true;
    }

    private void OnOptionSelectedByUser(TsvPasteReadOnlyColumnOptionViewModel selectedOption)
    {
        if (_disposed)
        {
            return;
        }

        if (ReferenceEquals(SelectedReadOnlyColumnOption, selectedOption))
        {
            selectedOption.SetSelectedSilently(true);
            return;
        }

        ApplySelectionSilently(selectedOption.Mode);
        ScheduleSave(immediate: true);
        _reportStatus?.Invoke($"貼り付け時の読み取り専用列の扱いを「{selectedOption.ShortDisplayName}」に変更しました");
    }

    private void ApplySelectionSilently(TsvPasteReadOnlyColumnMode mode)
    {
        if (!_optionsByMode.TryGetValue(mode, out var target))
        {
            target = _optionsByMode[TsvPasteReadOnlyColumnModeExtensions.DefaultMode];
        }

        foreach (var option in _readOnlyColumnOptions)
        {
            option.SetSelectedSilently(ReferenceEquals(option, target));
        }

        SelectedReadOnlyColumnOption = target;
    }

    private void ScheduleSave(bool immediate)
    {
        if (!_disposed)
        {
            _saveCoordinator.Schedule(ReadOnlyColumnMode.ToSettingKey(), immediate);
        }
    }
}
