using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;

namespace FLAC_Tag_Editor.ViewModels;

/// <summary>
/// トラック一覧 DataGrid のグループ化基準・展開／折りたたみ操作および TOML 永続化を担う ViewModel。
/// </summary>
public sealed partial class TrackGridGroupingViewModel : ViewModelBase, IDisposable
{
    private const int SaveDebounceMilliseconds = 250;
    private const int FlushSaveTimeoutSeconds = 5;
    private const string DefaultToolbarButtonText = "グループ";
    private const string ToolbarButtonPrefix = "グループ: ";
    private const string ClearedGroupingStatusMessage = "一覧のグループ化を解除しました";
    private const string RefreshedGroupingStatusMessage = "グループ表示を再整理しました";
    private const string ExpandedAllGroupsStatusMessage = "すべてのグループを展開しました";
    private const string CollapsedAllGroupsStatusMessage = "すべてのグループを折りたたみました";

    private readonly IAppSettingsService? _appSettingsService;
    private readonly Func<bool>? _hasTracks;
    private readonly Action<string>? _reportStatus;
    private readonly List<TrackGridGroupingOptionViewModel> _standardOptions;
    private readonly Dictionary<TrackGridGroupingKey, TrackGridGroupingOptionViewModel> _optionsByKey;
    private readonly object _saveLock = new();

    private Task _saveWorkerTask = Task.CompletedTask;
    private CancellationTokenSource? _delayCts;
    private SynchronizationContext? _lastSyncContext;
    private int _pendingDelayMs;
    private bool _isWorkerRunning;
    private bool _hasPendingSave;
    private bool _hasLoadError;
    private bool _isInitialized;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentKey))]
    [NotifyPropertyChangedFor(nameof(CurrentDefinition))]
    [NotifyPropertyChangedFor(nameof(IsGrouped))]
    [NotifyPropertyChangedFor(nameof(ToolbarButtonText))]
    [NotifyCanExecuteChangedFor(nameof(ExpandAllGroupsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CollapseAllGroupsCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshGroupsCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearGroupingCommand))]
    private TrackGridGroupingOptionViewModel _selectedOption;

    public TrackGridGroupingViewModel(
        IAppSettingsService? appSettingsService = null,
        Func<bool>? hasTracks = null,
        Action<string>? reportStatus = null)
    {
        _appSettingsService = appSettingsService;
        _hasTracks = hasTracks;
        _reportStatus = reportStatus;

        _standardOptions = TrackGridGroupingExtensions.StandardDefinitions
            .Select(def => new TrackGridGroupingOptionViewModel(def, OnOptionSelectedByUser))
            .ToList();

        Options.ReplaceAll(_standardOptions);
        _optionsByKey = _standardOptions.ToDictionary(opt => opt.GroupingKey);
        _selectedOption = _standardOptions[0];
        _selectedOption.SetSelectedSilently(true);
    }

    /// <summary>
    /// 標準グループ化基準の一覧（7 種）。
    /// </summary>
    public IReadOnlyList<TrackGridGroupingOptionViewModel> StandardOptions => _standardOptions;

    /// <summary>
    /// 独自タグ定義カタログ（<c>custom_tags.toml</c>）に連動する独自タググループ化基準の一覧。
    /// </summary>
    public BulkObservableCollection<TrackGridGroupingOptionViewModel> CustomTagOptions { get; } = [];

    /// <summary>
    /// 選択可能なすべてのグループ化基準の一覧（標準 7 種＋独自タグ）。
    /// </summary>
    public BulkObservableCollection<TrackGridGroupingOptionViewModel> Options { get; } = [];

    /// <summary>
    /// 独自タグのグループ化基準が 1 件以上登録されているかどうか。
    /// </summary>
    public bool HasCustomTagOptions => CustomTagOptions.Count > 0;

    /// <summary>
    /// 現在適用されている論理グループ化キー。
    /// </summary>
    public TrackGridGroupingKey CurrentKey => SelectedOption.GroupingKey;

    /// <summary>
    /// 現在適用されているグループ化定義。
    /// </summary>
    public TrackGridGroupingDefinition CurrentDefinition => SelectedOption.Definition;

    /// <summary>
    /// グループ化表示が有効かどうか。
    /// </summary>
    public bool IsGrouped => CurrentKey.IsGrouped;

    /// <summary>
    /// ツールバーのグループボタンに表示するラベル。
    /// </summary>
    public string ToolbarButtonText => IsGrouped
        ? ToolbarButtonPrefix + SelectedOption.DisplayName
        : DefaultToolbarButtonText;

    private bool CanOperateOnGroups => IsGrouped && (_hasTracks?.Invoke() ?? true);

    /// <summary>
    /// グループ化基準が変更された際に View 側へ適用を要求するイベント。
    /// </summary>
    public event EventHandler? GroupingChanged;

    /// <summary>
    /// 現在のグループ化基準のままグループ構成の再整理（Refresh）を要求するイベント。
    /// </summary>
    public event EventHandler? RefreshRequested;

    /// <summary>
    /// すべてのグループの展開を要求するイベント。
    /// </summary>
    public event EventHandler? ExpandAllRequested;

    /// <summary>
    /// すべてのグループの折りたたみを要求するイベント。
    /// </summary>
    public event EventHandler? CollapseAllRequested;

    /// <summary>
    /// 独自タグ定義カタログの変更（追加・Label 変更・並び替え・削除）に合わせてグループ化基準を動的同期する。
    /// </summary>
    public void SyncCustomTagDefinitions(IReadOnlyList<CustomTagDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (_disposed)
        {
            return;
        }

        var previousKey = CurrentKey;
        var previousDefinition = CurrentDefinition;

        var existingCustomOptions = new Dictionary<string, TrackGridGroupingOptionViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in CustomTagOptions)
        {
            if (!string.IsNullOrWhiteSpace(existing.CustomTagKey))
            {
                existingCustomOptions.TryAdd(existing.CustomTagKey, existing);
            }
        }

        var nextCustomOptions = new List<TrackGridGroupingOptionViewModel>(definitions.Count);
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var customDef in definitions)
        {
            if (customDef is null)
            {
                continue;
            }

            var trimmedKey = customDef.Key?.Trim() ?? string.Empty;
            if (trimmedKey.Length == 0 || !seenKeys.Add(trimmedKey))
            {
                continue;
            }

            var groupingDef = TrackGridGroupingExtensions.CreateCustomTagGroupingDefinition(customDef);
            TrackGridGroupingOptionViewModel option;
            if (existingCustomOptions.TryGetValue(trimmedKey, out var reusable))
            {
                reusable.UpdateDefinition(groupingDef);
                option = reusable;
            }
            else
            {
                option = new TrackGridGroupingOptionViewModel(groupingDef, OnOptionSelectedByUser);
            }

            nextCustomOptions.Add(option);
        }

        var nextAllOptions = new List<TrackGridGroupingOptionViewModel>(_standardOptions.Count + nextCustomOptions.Count);
        nextAllOptions.AddRange(_standardOptions);
        nextAllOptions.AddRange(nextCustomOptions);

        _optionsByKey.Clear();
        foreach (var opt in nextAllOptions)
        {
            _optionsByKey[opt.GroupingKey] = opt;
        }

        CustomTagOptions.ReplaceAll(nextCustomOptions);
        Options.ReplaceAll(nextAllOptions);
        OnPropertyChanged(nameof(HasCustomTagOptions));

        if (previousKey.IsCustomTag)
        {
            if (_optionsByKey.TryGetValue(previousKey, out var updatedOption))
            {
                ApplySelectionSilently(previousKey);
                if (previousDefinition != updatedOption.Definition)
                {
                    OnPropertyChanged(nameof(CurrentDefinition));
                    OnPropertyChanged(nameof(ToolbarButtonText));
                    GroupingChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            else
            {
                ApplySelectionSilently(TrackGridGroupingKey.None);
                GroupingChanged?.Invoke(this, EventArgs.Empty);

                if (_isInitialized && !_hasLoadError)
                {
                    ScheduleSave(immediate: false);
                }

                _reportStatus?.Invoke(
                    $"グループ化基準の独自タグ「{previousDefinition.DisplayName}」が削除されたため、グループ化を解除しました");
            }
        }
        else
        {
            ApplySelectionSilently(previousKey);
        }
    }

    /// <summary>
    /// 起動時に <c>settings.toml</c> からグループ化設定を読み込んで復元する。
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _appSettingsService is null)
        {
            _isInitialized = true;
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
                _hasLoadError = true;
                ApplySelectionSilently(TrackGridGroupingKey.None);
                GroupingChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            _hasLoadError = false;
            var savedKey = loadResult.Settings.TrackGrid?.GroupBy;
            if (TrackGridGroupingKey.TryParseSettingKey(savedKey, out var parsedKey)
                && _optionsByKey.ContainsKey(parsedKey))
            {
                ApplySelectionSilently(parsedKey);
            }
            else
            {
                ApplySelectionSilently(TrackGridGroupingKey.None);
            }

            GroupingChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // 終了時キャンセルは無視
        }
        catch
        {
            _hasLoadError = true;
            ApplySelectionSilently(TrackGridGroupingKey.None);
            GroupingChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _isInitialized = true;
        }
    }

    /// <summary>
    /// トラック一覧の増減に応じてグループ操作コマンドの活性状態を更新する。
    /// </summary>
    public void NotifyTracksChanged()
    {
        ExpandAllGroupsCommand.NotifyCanExecuteChanged();
        CollapseAllGroupsCommand.NotifyCanExecuteChanged();
        RefreshGroupsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// 保存完了・変更破棄などのタイミングでグループ構成の再整理を要求する（グループ化無効時は何もしない）。
    /// </summary>
    public void RequestRefresh()
    {
        if (_disposed || !IsGrouped)
        {
            return;
        }

        RefreshRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanOperateOnGroups))]
    private void ExpandAllGroups()
    {
        if (_disposed || !CanOperateOnGroups)
        {
            return;
        }

        ExpandAllRequested?.Invoke(this, EventArgs.Empty);
        _reportStatus?.Invoke(ExpandedAllGroupsStatusMessage);
    }

    [RelayCommand(CanExecute = nameof(CanOperateOnGroups))]
    private void CollapseAllGroups()
    {
        if (_disposed || !CanOperateOnGroups)
        {
            return;
        }

        CollapseAllRequested?.Invoke(this, EventArgs.Empty);
        _reportStatus?.Invoke(CollapsedAllGroupsStatusMessage);
    }

    [RelayCommand(CanExecute = nameof(CanOperateOnGroups))]
    private void RefreshGroups()
    {
        if (_disposed || !CanOperateOnGroups)
        {
            return;
        }

        RefreshRequested?.Invoke(this, EventArgs.Empty);
        _reportStatus?.Invoke(RefreshedGroupingStatusMessage);
    }

    [RelayCommand(CanExecute = nameof(IsGrouped))]
    private void ClearGrouping()
    {
        if (_disposed || !IsGrouped)
        {
            return;
        }

        if (_optionsByKey.TryGetValue(TrackGridGroupingKey.None, out var noneOption))
        {
            OnOptionSelectedByUser(noneOption);
        }
    }

    /// <summary>
    /// アプリケーション終了前に、デバウンス待ちの未保存設定を同期的にフラッシュする。
    /// </summary>
    public void FlushPendingSaveSync()
    {
        if (_appSettingsService is null)
        {
            return;
        }

        Task workerTask;
        lock (_saveLock)
        {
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
            workerTask.Wait(TimeSpan.FromSeconds(FlushSaveTimeoutSeconds));
        }
        catch
        {
            // 終了時のタイムアウト・保存失敗は握りつぶす
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_saveLock)
        {
            _hasPendingSave = false;
            _delayCts?.Cancel();
            _delayCts?.Dispose();
            _delayCts = null;
        }
    }

    private void OnOptionSelectedByUser(TrackGridGroupingOptionViewModel option)
    {
        if (_disposed)
        {
            return;
        }

        var changed = !ReferenceEquals(SelectedOption, option);
        ApplySelectionSilently(option.GroupingKey);

        if (!changed)
        {
            return;
        }

        GroupingChanged?.Invoke(this, EventArgs.Empty);

        if (_isInitialized || !_hasLoadError)
        {
            _hasLoadError = false;
            ScheduleSave(immediate: false);
        }

        _reportStatus?.Invoke(option.GroupingKey.IsGrouped
            ? $"一覧を「{option.DisplayName}」でグループ化しました"
            : ClearedGroupingStatusMessage);
    }

    private void ApplySelectionSilently(TrackGridGroupingKey key)
    {
        if (!_optionsByKey.TryGetValue(key, out var target))
        {
            target = _standardOptions[0];
        }

        foreach (var opt in Options)
        {
            opt.SetSelectedSilently(ReferenceEquals(opt, target));
        }

        if (!ReferenceEquals(SelectedOption, target))
        {
            SelectedOption = target;
        }
    }

    private void ScheduleSave(bool immediate)
    {
        if (_disposed || _appSettingsService is null)
        {
            return;
        }

        lock (_saveLock)
        {
            _hasPendingSave = true;
            _pendingDelayMs = immediate ? 0 : SaveDebounceMilliseconds;
            _lastSyncContext = SynchronizationContext.Current;
            _delayCts?.Cancel();

            if (!_isWorkerRunning)
            {
                _isWorkerRunning = true;
                _saveWorkerTask = RunSaveWorkerAsync();
            }
        }
    }

    private async Task RunSaveWorkerAsync()
    {
        while (true)
        {
            int delayMs;
            CancellationTokenSource? delayCts = null;
            SynchronizationContext? syncContext;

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

                    _hasPendingSave = false;
                }
            }

            if (_appSettingsService is null)
            {
                continue;
            }

            try
            {
                var groupBySettingKey = CurrentKey.ToSettingKey();
                await _appSettingsService
                    .UpdateAsync(settings =>
                    {
                        settings.TrackGrid ??= TrackGridSettings.CreateDefault();
                        settings.TrackGrid.GroupBy = groupBySettingKey;
                    }, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                if (!_disposed)
                {
                    var errorMessage = $"設定ファイルの保存に失敗しました: {ex.Message}";
                    if (syncContext is not null)
                    {
                        syncContext.Post(_ => _reportStatus?.Invoke(errorMessage), null);
                    }
                    else
                    {
                        _reportStatus?.Invoke(errorMessage);
                    }
                }
            }
        }
    }
}
