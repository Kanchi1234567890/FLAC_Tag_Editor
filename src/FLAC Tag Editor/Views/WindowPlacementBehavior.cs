using System;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using FLAC_Tag_Editor.ViewModels;

namespace FLAC_Tag_Editor.Views;

/// <summary>
/// <see cref="Window"/> の表示状態（最大化／通常表示）および通常表示時の幅・高さを
/// <see cref="MainWindowLayoutViewModel"/> と双方向同期する添付ビヘイビア。
/// </summary>
public static class WindowPlacementBehavior
{
    private static readonly ConditionalWeakTable<Window, PlacementState> States = new();

    public static readonly AttachedProperty<MainWindowLayoutViewModel?> LayoutProperty =
        AvaloniaProperty.RegisterAttached<Window, MainWindowLayoutViewModel?>(
            "Layout",
            typeof(WindowPlacementBehavior));

    static WindowPlacementBehavior()
    {
        LayoutProperty.Changed.AddClassHandler<Window>(OnLayoutChanged);
    }

    public static MainWindowLayoutViewModel? GetLayout(Window element) =>
        element.GetValue(LayoutProperty);

    public static void SetLayout(Window element, MainWindowLayoutViewModel? value) =>
        element.SetValue(LayoutProperty, value);

    private static PlacementState GetOrCreateState(Window window)
    {
        return States.GetValue(window, static w => new PlacementState(w));
    }

    private static void OnLayoutChanged(Window window, AvaloniaPropertyChangedEventArgs e)
    {
        var state = GetOrCreateState(window);
        Detach(window, state);

        state.ViewModel = e.NewValue as MainWindowLayoutViewModel;
        if (state.ViewModel is null)
        {
            return;
        }

        Attach(window, state);

        if (state.ViewModel.IsInitialized)
        {
            ApplyPlacementFromViewModel(window, state);
        }
    }

    private static void Attach(Window window, PlacementState state)
    {
        if (!state.IsWindowAttached)
        {
            window.Opened += state.OpenedHandler;
            window.PropertyChanged += state.PropertyChangedHandler;
            window.Closing += state.ClosingHandler;
            window.Closed += state.ClosedHandler;
            state.IsWindowAttached = true;
        }

        if (state.ViewModel is not null && !state.IsViewModelAttached)
        {
            state.ViewModel.PlacementRequested += state.PlacementRequestedHandler;
            state.IsViewModelAttached = true;
        }
    }

    private static void Detach(Window window, PlacementState state)
    {
        if (state.ViewModel is not null && state.IsViewModelAttached)
        {
            state.ViewModel.PlacementRequested -= state.PlacementRequestedHandler;
            state.IsViewModelAttached = false;
        }

        if (state.IsWindowAttached)
        {
            window.Opened -= state.OpenedHandler;
            window.PropertyChanged -= state.PropertyChangedHandler;
            window.Closing -= state.ClosingHandler;
            window.Closed -= state.ClosedHandler;
            state.IsWindowAttached = false;
        }
    }

    private static void ApplyPlacementFromViewModel(Window window, PlacementState state)
    {
        var vm = state.ViewModel;
        if (vm is null || !vm.IsInitialized)
        {
            return;
        }

        state.IsApplyingFromViewModel = true;
        try
        {
            if (vm.IsMaximized)
            {
                if (window.WindowState != WindowState.Maximized)
                {
                    window.Width = vm.NormalWidth;
                    window.Height = vm.NormalHeight;
                    state.HasAppliedNormalSize = true;
                    window.WindowState = WindowState.Maximized;
                }
                else
                {
                    // 既に最大化状態（初回 XAML 指定等）の場合は、次に通常表示へ戻した時点で保存済み通常サイズを適用する
                    state.HasAppliedNormalSize = false;
                }
            }
            else
            {
                if (window.WindowState != WindowState.Normal)
                {
                    window.WindowState = WindowState.Normal;
                }

                window.Width = vm.NormalWidth;
                window.Height = vm.NormalHeight;
                state.HasAppliedNormalSize = true;
            }
        }
        finally
        {
            state.IsApplyingFromViewModel = false;
        }
    }

    private static void OnWindowOpened(Window window, PlacementState state)
    {
        if (state.ViewModel is { IsInitialized: true })
        {
            ApplyPlacementFromViewModel(window, state);
        }
    }

    private static void OnWindowPropertyChanged(Window window, PlacementState state, AvaloniaPropertyChangedEventArgs e)
    {
        if (state.IsApplyingFromViewModel || state.ViewModel is not { IsInitialized: true })
        {
            return;
        }

        if (e.Property == Window.WindowStateProperty)
        {
            var newState = window.WindowState;
            if (newState == WindowState.Minimized)
            {
                // 最小化時は直前の最大化状態・通常サイズを保持する
                return;
            }

            if (newState == WindowState.Normal && !state.HasAppliedNormalSize)
            {
                // 最大化起動から初めて通常表示へ戻した際、保存済みの通常サイズを復元する
                state.IsApplyingFromViewModel = true;
                try
                {
                    window.Width = state.ViewModel.NormalWidth;
                    window.Height = state.ViewModel.NormalHeight;
                    state.HasAppliedNormalSize = true;
                }
                finally
                {
                    state.IsApplyingFromViewModel = false;
                }
            }

            ScheduleCapture(window, state, immediate: false);
            return;
        }

        if (e.Property == TopLevel.ClientSizeProperty)
        {
            if (window.WindowState == WindowState.Normal)
            {
                ScheduleCapture(window, state, immediate: false);
            }
        }
    }

    private static void OnWindowClosing(Window window, PlacementState state, WindowClosingEventArgs e)
    {
        if (e.Cancel || state.ViewModel is not { IsInitialized: true })
        {
            return;
        }

        CaptureCurrentWindowState(window, state, immediate: true);
    }

    private static void ScheduleCapture(Window window, PlacementState state, bool immediate)
    {
        if (state.IsCaptureScheduled)
        {
            return;
        }

        state.IsCaptureScheduled = true;
        Dispatcher.UIThread.Post(() =>
        {
            state.IsCaptureScheduled = false;
            CaptureCurrentWindowState(window, state, immediate);
        }, DispatcherPriority.Background);
    }

    private static void CaptureCurrentWindowState(Window window, PlacementState state, bool immediate)
    {
        if (state.IsApplyingFromViewModel || state.ViewModel is not { IsInitialized: true })
        {
            return;
        }

        var currentState = window.WindowState;
        if (currentState == WindowState.Minimized)
        {
            return;
        }

        if (currentState == WindowState.Maximized)
        {
            state.ViewModel.UpdateFromWindow(0, 0, isMaximized: true, immediate: immediate);
            return;
        }

        var size = window.ClientSize;
        if (double.IsFinite(size.Width) && double.IsFinite(size.Height) && size.Width > 0 && size.Height > 0)
        {
            state.ViewModel.UpdateFromWindow(size.Width, size.Height, isMaximized: false, immediate: immediate);
        }
    }

    private sealed class PlacementState
    {
        public PlacementState(Window window)
        {
            OpenedHandler = (_, _) => OnWindowOpened(window, this);
            PropertyChangedHandler = (_, e) => OnWindowPropertyChanged(window, this, e);
            ClosingHandler = (_, e) => OnWindowClosing(window, this, e);
            ClosedHandler = (_, _) => Detach(window, this);
            PlacementRequestedHandler = (_, _) =>
            {
                if (Dispatcher.UIThread.CheckAccess())
                {
                    ApplyPlacementFromViewModel(window, this);
                }
                else
                {
                    Dispatcher.UIThread.Post(() => ApplyPlacementFromViewModel(window, this));
                }
            };
        }

        public MainWindowLayoutViewModel? ViewModel { get; set; }
        public bool IsWindowAttached { get; set; }
        public bool IsViewModelAttached { get; set; }
        public bool IsApplyingFromViewModel { get; set; }
        public bool HasAppliedNormalSize { get; set; }
        public bool IsCaptureScheduled { get; set; }

        public EventHandler OpenedHandler { get; }
        public EventHandler<AvaloniaPropertyChangedEventArgs> PropertyChangedHandler { get; }
        public EventHandler<WindowClosingEventArgs> ClosingHandler { get; }
        public EventHandler ClosedHandler { get; }
        public EventHandler PlacementRequestedHandler { get; }
    }
}
