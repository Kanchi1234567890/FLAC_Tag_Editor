using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class MainWindowSaveNavigationTests
{
    [Fact]
    public async Task SaveSelected_SingleTrack_MovesSelectionToNextDisplayedTrack()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"),
            CreateTrack("03.flac", "Track 3", "Album A"));

        var first = harness.ViewModel.Tracks[0];
        var second = harness.ViewModel.Tracks[1];
        SelectSingleTrack(harness.ViewModel, first);
        first.Title = "Track 1 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.False(first.IsDirty);
        Assert.Same(second, harness.ViewModel.SelectedTrack);
        Assert.Equal([second], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WithCustomVisualOrderProvider_FollowsVisualOrderInsteadOfDisplayedTracksOrder()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album B"),
            CreateTrack("02.flac", "Track 2", "Album A"),
            CreateTrack("03.flac", "Track 3", "Album B"));

        var track1 = harness.ViewModel.Tracks[0];
        var track2 = harness.ViewModel.Tracks[1];
        var track3 = harness.ViewModel.Tracks[2];

        // グループ化／ソート結果（[track2, track1, track3]）を模擬
        harness.ViewModel.SetDisplayedTrackOrderProvider(() => [track2, track1, track3]);
        SelectSingleTrack(harness.ViewModel, track1);
        track1.Title = "Track 1 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.Same(track3, harness.ViewModel.SelectedTrack);
        Assert.Equal([track3], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WhenLastTrack_StaysOnLastTrackWithoutLooping()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"));

        var last = harness.ViewModel.Tracks[1];
        SelectSingleTrack(harness.ViewModel, last);
        last.Title = "Track 2 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.False(last.IsDirty);
        Assert.Same(last, harness.ViewModel.SelectedTrack);
        Assert.Equal([last], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WhenMultipleTracksSelectedAllDirty_DoesNotAdvanceSelection()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"),
            CreateTrack("03.flac", "Track 3", "Album A"));

        var first = harness.ViewModel.Tracks[0];
        var second = harness.ViewModel.Tracks[1];
        SelectTracks(harness.ViewModel, primary: first, first, second);
        first.Title = "Track 1 (Edited)";
        second.Title = "Track 2 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.False(first.IsDirty);
        Assert.False(second.IsDirty);
        Assert.Same(first, harness.ViewModel.SelectedTrack);
        Assert.Equal([first, second], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WhenMultipleTracksSelectedOnlyOneDirty_DoesNotAdvanceSelection()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"),
            CreateTrack("03.flac", "Track 3", "Album A"));

        var first = harness.ViewModel.Tracks[0];
        var second = harness.ViewModel.Tracks[1];
        SelectTracks(harness.ViewModel, primary: first, first, second);
        first.Title = "Track 1 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.False(first.IsDirty);
        Assert.Same(first, harness.ViewModel.SelectedTrack);
        Assert.Equal([first, second], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveAll_WhenSingleTrackSelected_DoesNotAdvanceSelection()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"));

        var first = harness.ViewModel.Tracks[0];
        SelectSingleTrack(harness.ViewModel, first);
        first.Title = "Track 1 (Edited)";

        await harness.ViewModel.SaveAllCommand.ExecuteAsync(null);

        Assert.False(first.IsDirty);
        Assert.Same(first, harness.ViewModel.SelectedTrack);
        Assert.Equal([first], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WhenSaveFails_DoesNotAdvanceSelection()
    {
        using var harness = await CreateLoadedHarnessAsync(
            failSave: true,
            CreateTrack("01.flac", "Track 1", "Album A"),
            CreateTrack("02.flac", "Track 2", "Album A"));

        var first = harness.ViewModel.Tracks[0];
        SelectSingleTrack(harness.ViewModel, first);
        first.Title = "Track 1 (Edited)";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.True(first.IsDirty);
        Assert.Same(first, harness.ViewModel.SelectedTrack);
        Assert.Equal([first], harness.ViewModel.SelectedTracks.ToArray());
    }

    [Fact]
    public async Task SaveSelected_WhenSavedTrackRemovedByFilter_StillMovesToPreSaveNextTrack()
    {
        using var harness = await CreateLoadedHarnessAsync(
            CreateTrack("01.flac", "Alpha Keep", "Album A"),
            CreateTrack("02.flac", "Alpha One", "Album A"),
            CreateTrack("03.flac", "Alpha Two", "Album A"));

        harness.ViewModel.SearchReplace.OpenFindCommand.Execute(null);
        harness.ViewModel.SearchReplace.SearchPattern = "Alpha";
        harness.ViewModel.SearchReplace.FilterMatchingOnly = true;

        var first = harness.ViewModel.Tracks[0];
        var second = harness.ViewModel.Tracks[1];
        var third = harness.ViewModel.Tracks[2];
        Assert.Equal([first, second, third], harness.ViewModel.DisplayedTracks.ToArray());

        // 2曲目を「Alpha」に一致しないタイトルへ変更して保存すると、保存後のフィルタ再評価で 2曲目が一覧から消える
        SelectSingleTrack(harness.ViewModel, second);
        second.Title = "Beta Changed";

        await harness.ViewModel.SaveSelectedCommand.ExecuteAsync(null);

        Assert.DoesNotContain(second, harness.ViewModel.DisplayedTracks);
        Assert.Same(third, harness.ViewModel.SelectedTrack);
        Assert.Equal([third], harness.ViewModel.SelectedTracks.ToArray());
    }

    private static FlacTrack CreateTrack(string fileName, string title, string album)
    {
        return new FlacTrack
        {
            FilePath = $@"C:\Music\{album}\{fileName}",
            FileName = fileName,
            Title = title,
            Artist = "Sample Artist",
            Album = album,
            AlbumArtist = "Sample Artist",
            Year = 2026,
            Duration = TimeSpan.FromMinutes(3)
        };
    }

    private static void SelectSingleTrack(MainWindowViewModel viewModel, TrackItemViewModel track)
    {
        viewModel.SelectedTrack = track;
        viewModel.SelectedTracks.ReplaceAll([track]);
    }

    private static void SelectTracks(
        MainWindowViewModel viewModel,
        TrackItemViewModel primary,
        params TrackItemViewModel[] selected)
    {
        viewModel.SelectedTrack = primary;
        viewModel.SelectedTracks.ReplaceAll(selected);
    }

    private static Task<TestHarness> CreateLoadedHarnessAsync(params FlacTrack[] tracks) =>
        CreateLoadedHarnessAsync(failSave: false, tracks);

    private static async Task<TestHarness> CreateLoadedHarnessAsync(bool failSave, params FlacTrack[] tracks)
    {
        var flacTagService = new FakeFlacTagService(tracks, failSave);
        var fileDialogService = new FakeFileDialogService(@"C:\Music");
        var audioPlayerService = new FakeAudioPlayerService();
        var viewModel = new MainWindowViewModel(
            flacTagService: flacTagService,
            fileDialogService: fileDialogService,
            dialogService: new FakeDialogService(),
            artworkService: new FakeArtworkService(),
            clipboardService: new FakeClipboardService(),
            tsvPasteService: new TsvPasteService(),
            textSearchReplaceService: new TextSearchReplaceService(),
            appSettingsService: new FakeAppSettingsService(),
            customTagDefinitionService: new FakeCustomTagDefinitionService(),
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

    private sealed class FakeFlacTagService(IReadOnlyList<FlacTrack> tracksToLoad, bool failSave) : IFlacTagService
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
            if (failSave)
            {
                return Task.FromResult(new TrackSaveResult
                {
                    Errors = list.Select(t => new TrackSaveError(t.FilePath, "Simulated save failure")).ToList()
                });
            }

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

    private sealed class FakeClipboardService : IClipboardService
    {
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
    }

    private sealed class FakeAppSettingsService : IAppSettingsService
    {
        public string SettingsFilePath => "settings.toml";

        public Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettingsLoadResult(AppSettings.CreateDefault(), IsLoadedFromFile: false, HasLoadError: false));

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class FakeCustomTagDefinitionService : ICustomTagDefinitionService
    {
        public string DefinitionsFilePath => "custom_tags.toml";

        public Task<CustomTagDefinitionLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomTagDefinitionLoadResult([], IsLoadedFromFile: false, HasLoadError: false, SkippedEntryCount: 0));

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
