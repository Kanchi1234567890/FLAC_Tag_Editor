using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.ViewModels;

namespace FLAC_Tag_Editor.Views;

/// <summary>
/// DataGrid の内部 <see cref="DataGridCollectionView"/> に対してグループ化定義の適用・再整理・
/// 全展開／全折りたたみを <see cref="TrackGridGroupingViewModel"/> と連携して制御する添付ビヘイビア。
/// </summary>
public static class DataGridGroupingBehavior
{
    private static readonly ConditionalWeakTable<DataGrid, SyncState> States = new();

    public static readonly AttachedProperty<TrackGridGroupingViewModel?> GroupingProperty =
        AvaloniaProperty.RegisterAttached<DataGrid, TrackGridGroupingViewModel?>(
            "Grouping",
            typeof(DataGridGroupingBehavior));

    static DataGridGroupingBehavior()
    {
        GroupingProperty.Changed.AddClassHandler<DataGrid>(OnGroupingChanged);
    }

    public static TrackGridGroupingViewModel? GetGrouping(DataGrid element) =>
        element.GetValue(GroupingProperty);

    public static void SetGrouping(DataGrid element, TrackGridGroupingViewModel? value) =>
        element.SetValue(GroupingProperty, value);

    private static SyncState GetOrCreateState(DataGrid dataGrid)
    {
        return States.GetValue(dataGrid, static grid => new SyncState(grid));
    }

    private static void OnGroupingChanged(DataGrid dataGrid, AvaloniaPropertyChangedEventArgs e)
    {
        var state = GetOrCreateState(dataGrid);
        Detach(dataGrid, state);

        state.ViewModel = e.NewValue as TrackGridGroupingViewModel;
        if (state.ViewModel is null)
        {
            return;
        }

        Attach(dataGrid, state);

        if (dataGrid.IsAttachedToVisualTree())
        {
            ApplyGrouping(dataGrid, state, forceRefresh: false);
        }
    }

    private static void Attach(DataGrid dataGrid, SyncState state)
    {
        if (!state.IsGridAttached)
        {
            dataGrid.AttachedToVisualTree += OnAttachedToVisualTree;
            dataGrid.DetachedFromVisualTree += OnDetachedFromVisualTree;
            dataGrid.PropertyChanged += state.GridPropertyChangedHandler;
            state.IsGridAttached = true;
        }

        AttachViewModelEvents(state);
    }

    private static void Detach(DataGrid dataGrid, SyncState state)
    {
        DetachViewModelEvents(state);

        if (state.IsGridAttached)
        {
            dataGrid.AttachedToVisualTree -= OnAttachedToVisualTree;
            dataGrid.DetachedFromVisualTree -= OnDetachedFromVisualTree;
            dataGrid.PropertyChanged -= state.GridPropertyChangedHandler;
            state.IsGridAttached = false;
        }
    }

    private static void AttachViewModelEvents(SyncState state)
    {
        if (state.ViewModel is null || state.IsViewModelAttached)
        {
            return;
        }

        state.ViewModel.GroupingChanged += state.GroupingChangedHandler;
        state.ViewModel.RefreshRequested += state.RefreshRequestedHandler;
        state.ViewModel.ExpandAllRequested += state.ExpandAllRequestedHandler;
        state.ViewModel.CollapseAllRequested += state.CollapseAllRequestedHandler;
        state.IsViewModelAttached = true;
    }

    private static void DetachViewModelEvents(SyncState state)
    {
        if (state.ViewModel is null || !state.IsViewModelAttached)
        {
            return;
        }

        state.ViewModel.GroupingChanged -= state.GroupingChangedHandler;
        state.ViewModel.RefreshRequested -= state.RefreshRequestedHandler;
        state.ViewModel.ExpandAllRequested -= state.ExpandAllRequestedHandler;
        state.ViewModel.CollapseAllRequested -= state.CollapseAllRequestedHandler;
        state.IsViewModelAttached = false;
    }

    private static void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not DataGrid dataGrid || !States.TryGetValue(dataGrid, out var state))
        {
            return;
        }

        AttachViewModelEvents(state);
        ApplyGrouping(dataGrid, state, forceRefresh: false);
    }

    private static void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is DataGrid dataGrid && States.TryGetValue(dataGrid, out var state))
        {
            DetachViewModelEvents(state);
        }
    }

    private static void OnGridPropertyChanged(DataGrid dataGrid, SyncState state, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DataGrid.ItemsSourceProperty && dataGrid.IsAttachedToVisualTree())
        {
            ScheduleApplyGrouping(dataGrid, state, forceRefresh: false);
        }
    }

    private static void ScheduleApplyGrouping(DataGrid dataGrid, SyncState state, bool forceRefresh)
    {
        if (state.IsRetryQueued)
        {
            state.PendingForceRefresh |= forceRefresh;
            return;
        }

        state.IsRetryQueued = true;
        state.PendingForceRefresh = forceRefresh;
        Dispatcher.UIThread.Post(() =>
        {
            state.IsRetryQueued = false;
            var pendingForce = state.PendingForceRefresh;
            state.PendingForceRefresh = false;

            if (dataGrid.IsAttachedToVisualTree())
            {
                ApplyGrouping(dataGrid, state, pendingForce);
            }
        }, DispatcherPriority.Loaded);
    }

    private static void ApplyGrouping(DataGrid dataGrid, SyncState state, bool forceRefresh)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ApplyGrouping(dataGrid, state, forceRefresh));
            return;
        }

        if (state.IsApplying || state.ViewModel is null)
        {
            return;
        }

        if (dataGrid.CollectionView is not DataGridCollectionView collectionView)
        {
            if (dataGrid.IsAttachedToVisualTree())
            {
                ScheduleApplyGrouping(dataGrid, state, forceRefresh);
            }

            return;
        }

        var definition = state.ViewModel.CurrentDefinition;
        var desiredKey = definition.GroupingKey;

        state.IsApplying = true;
        try
        {
            EnsureEditEnded(dataGrid);

            var previousSelected = dataGrid.SelectedItem;
            var currentDescriptor = collectionView.GroupDescriptions.Count == 1
                ? collectionView.GroupDescriptions[0] as TrackGridGroupDescription
                : null;
            var isSameDescriptor = currentDescriptor is not null
                                   && currentDescriptor.Definition == definition;

            if (desiredKey.IsNone)
            {
                if (collectionView.GroupDescriptions.Count > 0)
                {
                    using (collectionView.DeferRefresh())
                    {
                        collectionView.GroupDescriptions.Clear();
                    }
                }
            }
            else if (!isSameDescriptor)
            {
                using (collectionView.DeferRefresh())
                {
                    collectionView.GroupDescriptions.Clear();
                    collectionView.GroupDescriptions.Add(new TrackGridGroupDescription(definition));
                }
            }
            else if (forceRefresh)
            {
                collectionView.Refresh();
            }

            RestoreSelectionIfNeeded(dataGrid, collectionView, previousSelected);
        }
        finally
        {
            state.IsApplying = false;
        }
    }

    private static void SetAllGroupsExpanded(DataGrid dataGrid, SyncState state, bool expand)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => SetAllGroupsExpanded(dataGrid, state, expand));
            return;
        }

        if (state.IsApplying || dataGrid.CollectionView is not { IsGrouping: true, Groups: { Count: > 0 } groups })
        {
            return;
        }

        state.IsApplying = true;
        try
        {
            EnsureEditEnded(dataGrid);

            var snapshot = new List<DataGridCollectionViewGroup>(groups.Count);
            foreach (var entry in groups)
            {
                if (entry is DataGridCollectionViewGroup group)
                {
                    snapshot.Add(group);
                }
            }

            foreach (var group in snapshot)
            {
                if (expand)
                {
                    dataGrid.ExpandRowGroup(group, expandAllSubgroups: true);
                }
                else
                {
                    dataGrid.CollapseRowGroup(group, collapseAllSubgroups: true);
                }
            }
        }
        finally
        {
            state.IsApplying = false;
        }
    }

    private static void EnsureEditEnded(DataGrid dataGrid)
    {
        try
        {
            dataGrid.CommitEdit();
        }
        catch
        {
            try
            {
                dataGrid.CancelEdit();
            }
            catch
            {
                // 編集状態でない場合は無視
            }
        }
    }

    private static void RestoreSelectionIfNeeded(
        DataGrid dataGrid,
        DataGridCollectionView collectionView,
        object? previousSelected)
    {
        if (previousSelected is null)
        {
            return;
        }

        if (dataGrid.SelectedItem is null && collectionView.Contains(previousSelected))
        {
            dataGrid.SelectedItem = previousSelected;
        }
    }

    private sealed class TrackGridGroupDescription : DataGridGroupDescription
    {
        private readonly TrackGridGroupingDefinition _definition;

        public TrackGridGroupDescription(TrackGridGroupingDefinition definition)
        {
            _definition = definition;
        }

        public TrackGridGroupingDefinition Definition => _definition;

        public TrackGridGroupingKey GroupingKey => _definition.GroupingKey;

        public override string PropertyName => _definition.DisplayName;

        public override object GroupKeyFromItem(object item, int level, CultureInfo culture)
        {
            if (item is TrackItemViewModel track)
            {
                return track.GetGroupKey(_definition.GroupingKey, _definition.EmptyGroupLabel);
            }

            return _definition.EmptyGroupLabel;
        }

        public override bool KeysMatch(object groupKey, object itemKey)
        {
            if (groupKey is string left && itemKey is string right)
            {
                return StringComparer.CurrentCultureIgnoreCase.Equals(left, right);
            }

            return Equals(groupKey, itemKey);
        }
    }

    private sealed class SyncState
    {
        private readonly WeakReference<DataGrid> _gridRef;

        public SyncState(DataGrid dataGrid)
        {
            _gridRef = new WeakReference<DataGrid>(dataGrid);

            GridPropertyChangedHandler = (_, args) =>
            {
                if (_gridRef.TryGetTarget(out var grid))
                {
                    OnGridPropertyChanged(grid, this, args);
                }
            };

            GroupingChangedHandler = (_, _) =>
            {
                if (_gridRef.TryGetTarget(out var grid))
                {
                    ApplyGrouping(grid, this, forceRefresh: false);
                }
            };

            RefreshRequestedHandler = (_, _) =>
            {
                if (_gridRef.TryGetTarget(out var grid))
                {
                    ApplyGrouping(grid, this, forceRefresh: true);
                }
            };

            ExpandAllRequestedHandler = (_, _) =>
            {
                if (_gridRef.TryGetTarget(out var grid))
                {
                    SetAllGroupsExpanded(grid, this, expand: true);
                }
            };

            CollapseAllRequestedHandler = (_, _) =>
            {
                if (_gridRef.TryGetTarget(out var grid))
                {
                    SetAllGroupsExpanded(grid, this, expand: false);
                }
            };
        }

        public TrackGridGroupingViewModel? ViewModel { get; set; }
        public bool IsGridAttached { get; set; }
        public bool IsViewModelAttached { get; set; }
        public bool IsApplying { get; set; }
        public bool IsRetryQueued { get; set; }
        public bool PendingForceRefresh { get; set; }
        public EventHandler<AvaloniaPropertyChangedEventArgs> GridPropertyChangedHandler { get; }
        public EventHandler GroupingChangedHandler { get; }
        public EventHandler RefreshRequestedHandler { get; }
        public EventHandler ExpandAllRequestedHandler { get; }
        public EventHandler CollapseAllRequestedHandler { get; }
    }
}
