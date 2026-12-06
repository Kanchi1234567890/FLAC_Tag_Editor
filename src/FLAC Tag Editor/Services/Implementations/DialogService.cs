using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using FLAC_Tag_Editor.Views;

namespace FLAC_Tag_Editor.Services.Implementations;

/// <summary>
/// Avalonia のモーダルダイアログを表示するサービス実装。
/// </summary>
public sealed class DialogService : IDialogService
{
    private readonly IReplayGainService _replayGainService;
    private readonly IFlacConversionService _flacConversionService;
    private readonly IMediaPathClassifierService _mediaPathClassifierService;
    private readonly IFileDialogService _fileDialogService;
    private readonly IAppSettingsService _appSettingsService;
    private readonly IFilenameFormatPresetService _filenameFormatPresetService;

    public DialogService(
        IReplayGainService replayGainService,
        IFlacConversionService flacConversionService,
        IMediaPathClassifierService mediaPathClassifierService,
        IFileDialogService fileDialogService,
        IAppSettingsService appSettingsService,
        IFilenameFormatPresetService filenameFormatPresetService)
    {
        _replayGainService = replayGainService ?? throw new ArgumentNullException(nameof(replayGainService));
        _flacConversionService = flacConversionService ?? throw new ArgumentNullException(nameof(flacConversionService));
        _mediaPathClassifierService = mediaPathClassifierService ?? throw new ArgumentNullException(nameof(mediaPathClassifierService));
        _fileDialogService = fileDialogService ?? throw new ArgumentNullException(nameof(fileDialogService));
        _appSettingsService = appSettingsService ?? throw new ArgumentNullException(nameof(appSettingsService));
        _filenameFormatPresetService = filenameFormatPresetService ?? throw new ArgumentNullException(nameof(filenameFormatPresetService));
    }

    public async Task<UnsavedChangesAction> ConfirmUnsavedChangesAsync(UnsavedChangesPromptContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GetMainWindow() is not { } owner)
        {
            return UnsavedChangesAction.Cancel;
        }

        var viewModel = new UnsavedChangesDialogViewModel(context);
        var result = await ShowModalAsync<UnsavedChangesAction, UnsavedChangesAction?>(
            owner,
            new UnsavedChangesDialog(),
            viewModel,
            handler => viewModel.CloseRequested += handler,
            handler => viewModel.CloseRequested -= handler);

        return result ?? UnsavedChangesAction.Cancel;
    }

    public async Task<CustomTagManagerResult?> ShowCustomTagManagerAsync(
        IReadOnlyList<CustomTagDefinition> currentDefinitions,
        IReadOnlyList<string>? savedCustomColumnKeys = null)
    {
        ArgumentNullException.ThrowIfNull(currentDefinitions);

        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        var viewModel = new CustomTagManagerDialogViewModel(currentDefinitions, savedCustomColumnKeys);
        return await ShowModalAsync<CustomTagManagerResult?, CustomTagManagerResult>(
            owner,
            new CustomTagManagerDialog(),
            viewModel,
            handler => viewModel.CloseRequested += handler,
            handler => viewModel.CloseRequested -= handler);
    }

    public async Task<ReplayGainDialogResult?> ShowReplayGainAsync(ReplayGainDialogContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        using var viewModel = new ReplayGainDialogViewModel(
            context,
            _replayGainService,
            _fileDialogService,
            _appSettingsService);

        return await ShowModalAsync<ReplayGainDialogResult?, ReplayGainDialogResult>(
            owner,
            new ReplayGainDialog(),
            viewModel,
            handler => viewModel.CloseRequested += handler,
            handler => viewModel.CloseRequested -= handler);
    }

    public async Task<FilenameFormatDialogResult?> ShowFilenameFormatReplaceAsync(FilenameFormatDialogContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        var viewModel = new FilenameFormatDialogViewModel(context, _filenameFormatPresetService);
        await viewModel.LoadPresetsAsync();

        return await ShowModalAsync<FilenameFormatDialogResult?, FilenameFormatDialogResult>(
            owner,
            new FilenameFormatDialog(),
            viewModel,
            handler => viewModel.CloseRequested += handler,
            handler => viewModel.CloseRequested -= handler);
    }

    public async Task<FlacConversionDialogResult?> ShowFlacConversionAsync(FlacConversionDialogContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        using var viewModel = new FlacConversionDialogViewModel(
            context,
            _flacConversionService,
            _mediaPathClassifierService,
            _fileDialogService,
            _appSettingsService);
        await viewModel.LoadSettingsAsync();

        var modalResult = await ShowModalAsync<FlacConversionDialogResult?, FlacConversionDialogResult>(
            owner,
            new FlacConversionDialog(),
            viewModel,
            handler => viewModel.CloseRequested += handler,
            handler => viewModel.CloseRequested -= handler);

        return modalResult ?? viewModel.BuildDialogResult();
    }

    private static async Task<TDialogResult?> ShowModalAsync<TCloseArg, TDialogResult>(
        Window owner,
        Window dialog,
        object viewModel,
        Action<Action<TCloseArg>> subscribeClose,
        Action<Action<TCloseArg>> unsubscribeClose)
    {
        dialog.DataContext = viewModel;

        void OnCloseRequested(TCloseArg result)
        {
            dialog.Close(result);
        }

        subscribeClose(OnCloseRequested);
        try
        {
            return await dialog.ShowDialog<TDialogResult?>(owner);
        }
        finally
        {
            unsubscribeClose(OnCloseRequested);
        }
    }

    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow;
        }

        return null;
    }
}
