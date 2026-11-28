using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using TomlSettings;
using TomlSettings.Exceptions;
using TomlSettings.Serialization;
using TomlSettings.Storage;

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

        var serializerOptions = new TomlynSettingsSerializerOptions
        {
            AppendTrailingNewLine = true,
            UseInlineArrayOfTables = true
        };

        var serializer = new TomlynSettingsSerializer<FilenameFormatSettings>(serializerOptions);
        var fileStoreOptions = new FileSettingsStoreOptions
        {
            CreateDirectoryIfNotExists = true,
            OverwriteExistingFile = true
        };

        var fileStore = new FileSettingsStore<FilenameFormatSettings>(serializer, fileStoreOptions);
        _settingsStore = new FixedPathSettingsStore<FilenameFormatSettings>(fileStore, PresetsFilePath);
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

            if (result.Exception is SettingsFileNotFoundException or SettingsNotFoundException or FileNotFoundException)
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
                ErrorMessage: BuildLoadErrorMessage(result.Exception));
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

    private static string BuildLoadErrorMessage(Exception? exception)
    {
        return exception switch
        {
            SettingsParseException parseEx when parseEx.Line.HasValue =>
                $"TOML構文エラー ({parseEx.Line.Value}行目): {parseEx.ParseErrorDetails}",
            SettingsParseException parseEx =>
                $"TOML構文エラー: {parseEx.ParseErrorDetails}",
            SettingsStorageException storageEx =>
                storageEx.InnerException?.Message ?? storageEx.Message,
            not null => exception.Message,
            _ => "不明な読み込みエラーが発生しました。"
        };
    }
}
