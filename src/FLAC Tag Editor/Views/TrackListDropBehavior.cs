using System;
using System.Collections.Generic;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace FLAC_Tag_Editor.Views;

/// <summary>
/// トラック一覧領域へのローカルファイル・フォルダのドラッグ＆ドロップをViewModelコマンドへ橋渡しする添付ビヘイビア。
/// 右ペインのアートワークD&amp;Dと干渉しないよう、当該コンテナ内でイベント伝播を完結させる。
/// </summary>
public static class TrackListDropBehavior
{
    private const string DragOverClassName = "drag-over";

    public static readonly AttachedProperty<ICommand?> DropCommandProperty =
        AvaloniaProperty.RegisterAttached<Control, ICommand?>(
            "DropCommand",
            typeof(TrackListDropBehavior));

    public static readonly AttachedProperty<bool> IsDragOverProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>(
            "IsDragOver",
            typeof(TrackListDropBehavior),
            defaultValue: false);

    static TrackListDropBehavior()
    {
        DropCommandProperty.Changed.AddClassHandler<Control>(OnDropCommandChanged);
    }

    public static ICommand? GetDropCommand(Control element) =>
        element.GetValue(DropCommandProperty);

    public static void SetDropCommand(Control element, ICommand? value) =>
        element.SetValue(DropCommandProperty, value);

    public static bool GetIsDragOver(Control element) =>
        element.GetValue(IsDragOverProperty);

    public static void SetIsDragOver(Control element, bool value) =>
        element.SetValue(IsDragOverProperty, value);

    private static void OnDropCommandChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        var hadCommand = e.OldValue is ICommand;
        var hasCommand = e.NewValue is ICommand;

        if (!hadCommand && hasCommand)
        {
            DragDrop.SetAllowDrop(control, true);
            control.AddHandler(DragDrop.DragEnterEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
            control.AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
            control.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave, RoutingStrategies.Bubble, handledEventsToo: true);
            control.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        }
        else if (hadCommand && !hasCommand)
        {
            control.RemoveHandler(DragDrop.DragEnterEvent, OnDragOver);
            control.RemoveHandler(DragDrop.DragOverEvent, OnDragOver);
            control.RemoveHandler(DragDrop.DragLeaveEvent, OnDragLeave);
            control.RemoveHandler(DragDrop.DropEvent, OnDrop);
            SetDragOverState(control, false);
        }
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        if (!HasFileDropData(e.DataTransfer))
        {
            SetDragOverState(control, false);
            if (!e.Handled)
            {
                e.DragEffects = DragDropEffects.None;
                e.Handled = true;
            }

            return;
        }

        var command = GetDropCommand(control);
        var canDrop = command is not null && command.CanExecute(null);

        e.DragEffects = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
        SetDragOverState(control, canDrop);
        e.Handled = true;
    }

    private static void OnDragLeave(object? sender, DragEventArgs e)
    {
        if (sender is Control control)
        {
            SetDragOverState(control, false);
        }
    }

    private static void OnDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        SetDragOverState(control, false);

        if (!HasFileDropData(e.DataTransfer))
        {
            if (!e.Handled)
            {
                e.Handled = true;
            }

            return;
        }

        var command = GetDropCommand(control);
        if (command is not null)
        {
            var droppedPaths = ExtractLocalPaths(e.DataTransfer);
            if (command.CanExecute(droppedPaths))
            {
                command.Execute(droppedPaths);
            }
        }

        e.Handled = true;
    }

    private static void SetDragOverState(Control control, bool isDragOver)
    {
        control.SetValue(IsDragOverProperty, isDragOver);
        control.Classes.Set(DragOverClassName, isDragOver);
    }

    private static bool HasFileDropData(IDataTransfer dataTransfer)
    {
        return dataTransfer.Contains(DataFormat.File);
    }

    private static List<string> ExtractLocalPaths(IDataTransfer dataTransfer)
    {
        var localPaths = new List<string>();
        var items = TryGet(() => dataTransfer.TryGetFiles());
        if (items is { Length: > 0 })
        {
            foreach (var storageItem in items)
            {
                var localPath = TryGet(() => storageItem.TryGetLocalPath());
                if (!string.IsNullOrWhiteSpace(localPath))
                {
                    localPaths.Add(localPath);
                }
            }
        }

        return localPaths;
    }

    private static T? TryGet<T>(Func<T?> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return default;
        }
    }
}
