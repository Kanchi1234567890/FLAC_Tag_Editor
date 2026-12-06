using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class MainWindowTsvPasteTests
{
    [Fact]
    public async Task AppSettingsService_RoundTripsTsvPasteReadOnlyColumnMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-paste-settings-{Guid.NewGuid():N}");
        var settingsPath = Path.Combine(tempDir, "settings.toml");

        try
        {
            using var service = new AppSettingsService(settingsPath);
            await service.UpdateAsync(settings =>
            {
                settings.TrackGrid ??= TrackGridSettings.CreateDefault();
                settings.TrackGrid.TsvPasteReadOnlyColumnMode =
                    TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns.ToSettingKey();
            });

            var loaded = await service.LoadAsync();
            Assert.False(loaded.HasLoadError);
            Assert.True(loaded.IsLoadedFromFile);
            Assert.Equal(
                TsvPasteReadOnlyColumnModeExtensions.SkipReadOnlyColumnsSettingKey,
                loaded.Settings.TrackGrid.TsvPasteReadOnlyColumnMode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PasteSettings_DefaultsToPreserveAndRestoresAndPersistsWithoutOverwritingOtherTrackGridFields()
    {
        var initialSettings = AppSettings.CreateDefault();
        initialSettings.TrackGrid.GroupBy = "Album";
        initialSettings.TrackGrid.TsvPasteReadOnlyColumnMode = TsvPasteReadOnlyColumnModeExtensions.SkipReadOnlyColumnsSettingKey;

        var settingsService = new RecordingAppSettingsService(initialSettings);
        string? lastStatus = null;
        using var pasteSettings = new TsvPasteSettingsViewModel(settingsService, msg => lastStatus = msg);

        Assert.Equal(TsvPasteReadOnlyColumnMode.PreserveColumnPositions, pasteSettings.ReadOnlyColumnMode);

        await pasteSettings.LoadAsync();
        Assert.Equal(TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns, pasteSettings.ReadOnlyColumnMode);
        Assert.True(pasteSettings.ReadOnlyColumnOptions.Single(o => o.Mode == TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns).IsSelected);

        pasteSettings.SetReadOnlyColumnMode(TsvPasteReadOnlyColumnMode.PreserveColumnPositions);
        pasteSettings.FlushPendingSaveSync();

        Assert.Equal(TsvPasteReadOnlyColumnMode.PreserveColumnPositions, pasteSettings.ReadOnlyColumnMode);
        Assert.Equal(TsvPasteReadOnlyColumnModeExtensions.PreserveColumnPositionsSettingKey, settingsService.CurrentSettings.TrackGrid.TsvPasteReadOnlyColumnMode);
        Assert.Equal("Album", settingsService.CurrentSettings.TrackGrid.GroupBy);
        Assert.NotNull(lastStatus);
        Assert.Contains("列位置 1 対 1 対応", lastStatus);
    }

    [Fact]
    public async Task PasteTsv_PreserveMode_SkipsCellOnReadOnlyColumnAndKeepsColumnAlignment()
    {
        using var harness = await CreateLoadedHarnessAsync(
            clipboardText: "New Title\tIgnoredDuration\tNew Artist",
            CreateTrack("01.flac", "Old Title", "Old Artist"));

        var track = harness.ViewModel.Tracks[0];
        var request = new TsvPasteRequest
        {
            OrderedFilePaths = [track.FilePath],
            StartRowIndex = 0,
            OrderedColumns =
            [
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist)
            ],
            StartColumnIndex = 0
        };

        await harness.ViewModel.PasteTsvCommand.ExecuteAsync(request);

        Assert.Equal("New Title", track.Title);
        Assert.Equal("New Artist", track.Artist);
        Assert.Contains("読み取り専用 1 件スキップ", harness.ViewModel.StatusMessage);
        Assert.DoesNotContain("編集不可列をスキップして適用", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task PasteTsv_SkipMode_WhenCrossingReadOnlyColumns_CompactsIntoEditableColumnsAndAnnotatesStatus()
    {
        using var harness = await CreateLoadedHarnessAsync(
            clipboardText: "New Title\tNew Artist\tCustomLabel",
            CreateTrack("01.flac", "Old Title", "Old Artist"));

        harness.ViewModel.PasteSettings.SetReadOnlyColumnMode(TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        var track = harness.ViewModel.Tracks[0];
        var request = new TsvPasteRequest
        {
            OrderedFilePaths = [track.FilePath],
            StartRowIndex = 0,
            OrderedColumns =
            [
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.FileName),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Artwork),
                TrackGridColumnId.ForCustomTag("LABEL")
            ],
            StartColumnIndex = 0
        };

        await harness.ViewModel.PasteTsvCommand.ExecuteAsync(request);

        Assert.Equal("New Title", track.Title);
        Assert.Equal("New Artist", track.Artist);
        Assert.Equal("CustomLabel", track.GetCustomTagValue("LABEL"));
        Assert.Contains("編集不可列をスキップして適用", harness.ViewModel.StatusMessage);
        Assert.DoesNotContain("読み取り専用", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task PasteTsv_SkipMode_WhenNoReadOnlyColumnCrossed_DoesNotAnnotateBypassNoteInStatus()
    {
        using var harness = await CreateLoadedHarnessAsync(
            clipboardText: "New Title\tNew Artist",
            CreateTrack("01.flac", "Old Title", "Old Artist"));

        harness.ViewModel.PasteSettings.SetReadOnlyColumnMode(TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        var track = harness.ViewModel.Tracks[0];
        var request = new TsvPasteRequest
        {
            OrderedFilePaths = [track.FilePath],
            StartRowIndex = 0,
            OrderedColumns =
            [
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration)
            ],
            StartColumnIndex = 0
        };

        await harness.ViewModel.PasteTsvCommand.ExecuteAsync(request);

        Assert.Equal("New Title", track.Title);
        Assert.Equal("New Artist", track.Artist);
        Assert.DoesNotContain("編集不可列をスキップして適用", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task PasteTsv_SkipMode_WithMultipleRowsAndInvalidValue_ReportsBothBypassAndInvalidNotes()
    {
        using var harness = await CreateLoadedHarnessAsync(
            clipboardText: "Title 1\t2025\r\nTitle 2\tNotAYear",
            CreateTrack("01.flac", "Old 1", "Artist 1"),
            CreateTrack("02.flac", "Old 2", "Artist 2"));

        harness.ViewModel.PasteSettings.SetReadOnlyColumnMode(TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        var request = new TsvPasteRequest
        {
            OrderedFilePaths = harness.ViewModel.Tracks.Select(t => t.FilePath).ToList(),
            StartRowIndex = 0,
            OrderedColumns =
            [
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
                TrackGridColumnId.ForStandard(TrackGridColumnKind.Year)
            ],
            StartColumnIndex = 0
        };

        await harness.ViewModel.PasteTsvCommand.ExecuteAsync(request);

        Assert.Equal("Title 1", harness.ViewModel.Tracks[0].Title);
        Assert.Equal("2025", harness.ViewModel.Tracks[0].YearText);
        Assert.Equal("Title 2", harness.ViewModel.Tracks[1].Title);
        Assert.Equal("2026", harness.ViewModel.Tracks[1].YearText);
        Assert.Contains("編集不可列をスキップして適用", harness.ViewModel.StatusMessage);
        Assert.Contains("書式不正 1 件スキップ", harness.ViewModel.StatusMessage);
    }

    private static FlacTrack CreateTrack(string fileName, string title, string artist)
    {
        return new FlacTrack
        {
            FilePath = $@"C:\Music\Album\{fileName}",
            FileName = fileName,
            Title = title,
            Artist = artist,
            Album = "Sample Album",
            AlbumArtist = artist,
            Year = 2026,
            Duration = TimeSpan.FromMinutes(3)
        };
    }

    private static async Task<TestHarness> CreateLoadedHarnessAsync(string clipboardText, params FlacTrack[] tracks)
    {
        var flacTagService = new FakeFlacTagService(tracks);
        var fileDialogService = new FakeFileDialogService(@"C:\Music");
        var audioPlayerService = new FakeAudioPlayerService();
        var settingsService = new RecordingAppSettingsService(AppSettings.CreateDefault());
        var viewModel = new MainWindowViewModel(
            flacTagService: flacTagService,
            fileDialogService: fileDialogService,
            dialogService: new FakeDialogService(),
            artworkService: new FakeArtworkService(),
            clipboardService: new FakeClipboardService(clipboardText),
            tsvPasteService: new TsvPasteService(),
            textSearchReplaceService: new TextSearchReplaceService(),
            appSettingsService: settingsService,
            customTagDefinitionService: new FakeCustomTagDefinitionService(
                [new CustomTagDefinition("LABEL", "レーベル", IsVisible: true)]),
            audioPlayerService: audioPlayerService,
            mediaPathClassifierService: new MediaPathClassifierService());

        await viewModel.OpenFolderCommand.ExecuteAsync(null);
        return new TestHarness(viewModel, audioPlayerService);
    }

    private sealed class TestHarness(MainWindowViewModel viewModel, FakeAudioPlayerService audioPlayerService) : IDisposable
    {
        public MainWindowViewModel ViewModel { get; } = viewModel;

        public void Dispose()
        {
            ViewModel.Dispose();
            audioPlayerService.Dispose();
        }
    }

    private sealed class RecordingAppSettingsService(AppSettings initialSettings) : IAppSettingsService
    {
        public AppSettings CurrentSettings { get; private set; } = initialSettings;

        public string SettingsFilePath => "settings.toml";

        public Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettingsLoadResult(CurrentSettings, IsLoadedFromFile: true, HasLoadError: false));

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            CurrentSettings = settings;
            return Task.CompletedTask;
        }

        public Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default)
        {
            update(CurrentSettings);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeFlacTagService(IReadOnlyList<FlacTrack> tracksToLoad) : IFlacTagService
    {
        public Task<FlacTrack> LoadTrackAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(tracksToLoad.First(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase)));

        public Task<TrackLoadResult> LoadTracksFromFilesAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracksToLoad });

        public Task<TrackLoadResult> LoadTracksFromFolderAsync(
            string folderPath,
            bool includeSubdirectories = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracksToLoad });

        public Task<FlacTrack> SaveTrackAsync(FlacTrack track, CancellationToken cancellationToken = default) =>
            Task.FromResult(track);

        public Task<TrackSaveResult> SaveTracksAsync(IEnumerable<FlacTrack> tracks, CancellationToken cancellationToken = default)
        {
            var list = tracks.ToList();
            return Task.FromResult(new TrackSaveResult
            {
                SavedTracks = list,
                SavedEntries = list.Select(t => new SavedTrackEntry(t.FilePath, t)).ToList()
            });
        }
    }

    private sealed class FakeFileDialogService(string folderPath) : IFileDialogService
    {
        public Task<string?> OpenFolderAsync(string title) => Task.FromResult<string?>(folderPath);
        public Task<IReadOnlyList<string>> OpenFlacFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> OpenConvertibleMediaFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenImageFileAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenImageFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenFfmpegExecutableAsync(string title) => Task.FromResult<string?>(null);
    }

    private sealed class FakeDialogService : IDialogService
    {
        public Task<UnsavedChangesAction> ConfirmUnsavedChangesAsync(UnsavedChangesPromptContext context) =>
            Task.FromResult(UnsavedChangesAction.Cancel);

        public Task<CustomTagManagerResult?> ShowCustomTagManagerAsync(
            IReadOnlyList<CustomTagDefinition> currentDefinitions,
            IReadOnlyList<string>? savedCustomColumnKeys = null) =>
            Task.FromResult<CustomTagManagerResult?>(null);

        public Task<ReplayGainDialogResult?> ShowReplayGainAsync(ReplayGainDialogContext context) =>
            Task.FromResult<ReplayGainDialogResult?>(null);

        public Task<FilenameFormatDialogResult?> ShowFilenameFormatReplaceAsync(FilenameFormatDialogContext context) =>
            Task.FromResult<FilenameFormatDialogResult?>(null);

        public Task<FlacConversionDialogResult?> ShowFlacConversionAsync(FlacConversionDialogContext context) =>
            Task.FromResult<FlacConversionDialogResult?>(null);
    }

    private sealed class FakeArtworkService : IArtworkService
    {
        public Task<ArtworkImage> LoadFromFileAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> DownloadFromUrlAsync(string imageUrl, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> ResolveFromDropAsync(ArtworkDropPayload payload, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeClipboardService(string? text) : IClipboardService
    {
        public Task<string?> GetTextAsync() => Task.FromResult(text);
    }

    private sealed class FakeCustomTagDefinitionService(IReadOnlyList<CustomTagDefinition> definitions) : ICustomTagDefinitionService
    {
        public string DefinitionsFilePath => "custom_tags.toml";

        public Task<CustomTagDefinitionLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomTagDefinitionLoadResult(definitions, IsLoadedFromFile: true, HasLoadError: false, SkippedEntryCount: 0));

        public Task SaveAsync(IReadOnlyList<CustomTagDefinition> definitions, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeAudioPlayerService : IAudioPlayerService
    {
        public AudioPlaybackState State => AudioPlaybackState.Stopped;
        public string? CurrentFilePath => null;
        public TimeSpan CurrentPosition => TimeSpan.Zero;
        public TimeSpan Duration => TimeSpan.Zero;
        public double Volume { get; set; } = AudioPlayerSettings.DefaultVolume;
        public bool IsMuted { get; set; }

#pragma warning disable CS0067
        public event EventHandler<AudioPlaybackState>? StateChanged;
        public event EventHandler<AudioPlaybackStoppedEventArgs>? PlaybackStopped;
#pragma warning restore CS0067

        public void Load(string filePath) { }
        public void Play() { }
        public void Pause() { }
        public void Stop() { }
        public void Seek(TimeSpan position) { }
        public void ReleaseFile() { }
        public void Dispose() { }
    }
}
