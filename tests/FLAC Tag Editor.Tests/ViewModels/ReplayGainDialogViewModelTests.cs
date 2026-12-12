using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class ReplayGainDialogViewModelTests
{
    [Theory]
    [InlineData(true, 3, "3 / 3 (100%)")]
    [InlineData(false, 2, "2 / 2 (100%)")]
    public async Task StartCalculationCommand_CompletesAt100PercentAndUpdatesProgressCountText(
        bool trackAndAlbumMode,
        int reportedTotalSteps,
        string expectedProgressCountText)
    {
        var tracks = new[]
        {
            new ReplayGainTrackInput(@"C:\Music\Album\01.flac", "01.flac", @"C:\Music\Album", "Album", "Artist", 44_100, 16, 2),
            new ReplayGainTrackInput(@"C:\Music\Album\02.flac", "02.flac", @"C:\Music\Album", "Album", "Artist", 44_100, 16, 2)
        };

        var rgService = new FakeReplayGainService { NextTotalSteps = reportedTotalSteps };
        using var viewModel = new ReplayGainDialogViewModel(
            new ReplayGainDialogContext(tracks, SelectedTracks: [], PreferSelectedTracks: false, InitialFfmpegPath: string.Empty),
            rgService,
            new FakeFileDialogService(),
            new FakeAppSettingsService());

        viewModel.IsTrackAndAlbumMode = trackAndAlbumMode;
        viewModel.IsTrackOnlyMode = !trackAndAlbumMode;

        await viewModel.StartCalculationCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.SucceededCount);
        Assert.Equal(0, viewModel.FailedCount);
        Assert.Equal(100.0, viewModel.ProgressPercent);
        Assert.Equal(expectedProgressCountText, viewModel.ProgressCountText);
    }

    private sealed class FakeReplayGainService : IReplayGainService
    {
        public int NextTotalSteps { get; set; }

        public Task<FfmpegValidationResult> ValidateFfmpegAsync(string? configuredPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FfmpegValidationResult(true, @"C:\ffmpeg\ffmpeg.exe", "ffmpeg version 7.1", null, true));

        public Task<ReplayGainBatchResult> CalculateAsync(
            IReadOnlyList<ReplayGainTrackInput> tracks,
            ReplayGainOptions options,
            IProgress<ReplayGainProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var results = tracks.Select(t => new ReplayGainTrackResult(
                t.FilePath,
                t.FileName,
                "Artist - Album",
                Succeeded: true,
                TrackGainDb: -6.20,
                TrackPeak: 0.980000,
                AlbumGainDb: options.Mode == ReplayGainCalculationMode.TrackAndAlbum ? -6.00 : null,
                AlbumPeak: options.Mode == ReplayGainCalculationMode.TrackAndAlbum ? 0.990000 : null)).ToList();

            return Task.FromResult(new ReplayGainBatchResult(
                results,
                @"C:\ffmpeg\ffmpeg.exe",
                AlbumGroupCount: 1,
                SucceededCount: results.Count,
                FailedCount: 0,
                TotalSteps: NextTotalSteps));
        }
    }

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<string?> OpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenFlacFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> OpenConvertibleMediaFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenImageFileAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenImageFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenFfmpegExecutableAsync(string title) => Task.FromResult<string?>(null);
    }

    private sealed class FakeAppSettingsService : IAppSettingsService
    {
        public AppSettings Current { get; private set; } = AppSettings.CreateDefault();
        public string SettingsFilePath => "settings.toml";

        public Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettingsLoadResult(Current, IsLoadedFromFile: true, HasLoadError: false));

        public Task SaveAsync(AppSettings newSettings, CancellationToken cancellationToken = default)
        {
            Current = newSettings;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default)
        {
            update(Current);
            return Task.CompletedTask;
        }
    }
}
