using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using TomlSettings;

namespace FLAC_Tag_Editor.Services.Implementations;

/// <summary>
/// <c>TomlSettings</c> を用いて実行フォルダ直下の <c>settings.toml</c> へ設定を読み書きするサービス実装。
/// </summary>
public sealed class AppSettingsService : IAppSettingsService, IDisposable
{
    private const string SettingsFileName = "settings.toml";

    private readonly ISettingsStore<AppSettings> _settingsStore;
    private readonly SemaphoreSlim _ioGate = new(1, 1);
    private AppSettings? _currentSettings;
    private bool _disposed;

    public AppSettingsService()
        : this(Path.Combine(AppContext.BaseDirectory, SettingsFileName))
    {
    }

    public AppSettingsService(string settingsFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsFilePath);

        SettingsFilePath = settingsFilePath;
        _settingsStore = TomlSettingsStoreHelper.CreateFixedPathStore<AppSettings>(SettingsFilePath);
    }

    public string SettingsFilePath { get; }

    public async Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await _settingsStore.TryLoadAsync(cancellationToken).ConfigureAwait(false);
            if (result.Succeeded && result.Value is not null)
            {
                _currentSettings = result.Value;
                return new AppSettingsLoadResult(
                    Settings: result.Value,
                    IsLoadedFromFile: true,
                    HasLoadError: false);
            }

            var defaultSettings = AppSettings.CreateDefault();
            _currentSettings = defaultSettings;

            if (TomlSettingsStoreHelper.IsFileNotFound(result.Exception))
            {
                return new AppSettingsLoadResult(
                    Settings: defaultSettings,
                    IsLoadedFromFile: false,
                    HasLoadError: false);
            }

            return new AppSettingsLoadResult(
                Settings: defaultSettings,
                IsLoadedFromFile: false,
                HasLoadError: true,
                ErrorMessage: TomlSettingsStoreHelper.BuildLoadErrorMessage(result.Exception));
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _currentSettings = settings;
            await _settingsStore.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ioGate.Release();
        }
    }

    public async Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _ioGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_currentSettings is null)
            {
                var loadResult = await _settingsStore.TryLoadAsync(cancellationToken).ConfigureAwait(false);
                _currentSettings = loadResult.Succeeded && loadResult.Value is not null
                    ? loadResult.Value
                    : AppSettings.CreateDefault();
            }

            update(_currentSettings);
            await _settingsStore.SaveAsync(_currentSettings, cancellationToken).ConfigureAwait(false);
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
