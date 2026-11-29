using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using TomlSettings;

namespace FLAC_Tag_Editor.Services.Implementations;

/// <summary>
/// <c>TomlSettings</c> を用いて実行フォルダ直下の <c>filename_formats.toml</c> へファイル名書式プリセットを読み書きするサービス実装。
/// </summary>
public sealed class FilenameFormatPresetService : IFilenameFormatPresetService, IDisposable
{
    private const string PresetsFileName = "filename_formats.toml";

    private readonly ISettingsStore<FilenameFormatSettings> _settingsStore;
    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private bool _disposed;

    public FilenameFormatPresetService()
        : this(Path.Combine(AppContext.BaseDirectory, PresetsFileName))
    {
    }

    public FilenameFormatPresetService(string presetsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presetsFilePath);

        PresetsFilePath = presetsFilePath;
        _settingsStore = TomlSettingsStoreHelper.CreateFixedPathStore<FilenameFormatSettings>(PresetsFilePath);
    }

    public string PresetsFilePath { get; }

    public async Task<FilenameFormatPresetLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await _settingsStore.TryLoadAsync(cancellationToken).ConfigureAwait(false);
            if (result.Succeeded && result.Value is not null)
            {
                var (presets, selectedPresetId, invalidCharMode, skippedCount) =
                    FilenameFormatRules.Normalize(result.Value);
                return new FilenameFormatPresetLoadResult(
                    Presets: presets,
                    SelectedPresetId: selectedPresetId,
                    InvalidCharMode: invalidCharMode,
                    IsLoadedFromFile: true,
                    HasLoadError: false,
                    SkippedPresetCount: skippedCount);
            }

            var defaultPresets = FilenameFormatRules.CreateDefaultPresets();
            var defaultSelectedId = defaultPresets[0].Id;

            if (TomlSettingsStoreHelper.IsFileNotFound(result.Exception))
            {
                return new FilenameFormatPresetLoadResult(
                    Presets: defaultPresets,
                    SelectedPresetId: defaultSelectedId,
                    InvalidCharMode: InvalidFileNameCharModeExtensions.DefaultMode,
                    IsLoadedFromFile: false,
                    HasLoadError: false,
                    SkippedPresetCount: 0);
            }

            return new FilenameFormatPresetLoadResult(
                Presets: defaultPresets,
                SelectedPresetId: defaultSelectedId,
                InvalidCharMode: InvalidFileNameCharModeExtensions.DefaultMode,
                IsLoadedFromFile: false,
                HasLoadError: true,
                SkippedPresetCount: 0,
                ErrorMessage: TomlSettingsStoreHelper.BuildLoadErrorMessage(result.Exception));
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task SaveAsync(
        IReadOnlyList<FilenameFormatPreset> presets,
        string? selectedPresetId,
        InvalidFileNameCharMode invalidCharMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presets);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var settings = FilenameFormatRules.ToSettings(presets, selectedPresetId, invalidCharMode);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _settingsStore.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _ioGate.Dispose();
    }
}
