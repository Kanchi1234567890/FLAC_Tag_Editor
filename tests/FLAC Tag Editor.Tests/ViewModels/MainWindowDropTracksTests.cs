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

public sealed class MainWindowDropTracksTests
{
    [Fact]
    public async Task DropTracks_IntoEmptyList_LoadsFlacTracksAndSelectsFirstTrack()
    {
        var track1 = CreateTrack(@"C:\Music\AlbumA\01.flac", "Track 1", "Album A");
        var track2 = CreateTrack(@"C:\Music\AlbumA\02.flac", "Track 2", "Album A");

        using var harness = CreateHarness(
            availableTracks: [track1, track2],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [track1.FilePath, track2.FilePath],
                ValidSourcePaths = [@"C:\Music\AlbumA"]
            });

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\AlbumA"]);

        Assert.Equal(2, harness.ViewModel.Tracks.Count);
        Assert.Equal(["01.flac", "02.flac"], harness.ViewModel.Tracks.Select(t => t.FileName).ToArray());
        Assert.Same(harness.ViewModel.Tracks[0], harness.ViewModel.SelectedTrack);
        Assert.Equal(@"C:\Music\AlbumA", harness.ViewModel.CurrentSourcePath);
        Assert.Equal("2 件のFLACファイルを追加しました", harness.ViewModel.StatusMessage);
        Assert.Empty(harness.ViewModel.LastDroppedConvertibleItems);
        Assert.Equal(0, harness.DialogService.FlacConversionCallCount);
    }

    [Fact]
    public async Task DropTracks_IntoPopulatedList_AppendsNewTracksSkipsDuplicatesAndPreservesSelectionAndDirtyEdits()
    {
        var track1 = CreateTrack(@"C:\Music\AlbumA\01.flac", "Track 1", "Album A");
        var track2 = CreateTrack(@"C:\Music\AlbumA\02.flac", "Track 2", "Album A");
        var track3 = CreateTrack(@"C:\Music\AlbumB\03.flac", "Track 3", "Album B");

        using var harness = CreateHarness(
            availableTracks: [track1, track2, track3],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [track1.FilePath, track2.FilePath],
                ValidSourcePaths = [@"C:\Music\AlbumA"]
            });

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\AlbumA"]);

        var secondTrackVm = harness.ViewModel.Tracks[1];
        harness.ViewModel.SelectedTrack = secondTrackVm;
        harness.ViewModel.SelectedTracks.ReplaceAll([secondTrackVm]);
        secondTrackVm.Title = "Edited Title";
        Assert.True(secondTrackVm.IsDirty);

        // 読み込み済みの 01.flac と新規の 03.flac を混在ドロップ
        harness.ClassifierService.NextResult = new DroppedMediaClassificationResult
        {
            FlacFilePaths = [track1.FilePath, track3.FilePath],
            ValidSourcePaths = [track1.FilePath, track3.FilePath]
        };
        harness.FlacTagService.RequestedFilePathsLog.Clear();

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([track1.FilePath, track3.FilePath]);

        // 既存重複の 01.flac は再読み込みせず 03.flac のみ TagLib 読み込み要求されること
        var requestedBatch = Assert.Single(harness.FlacTagService.RequestedFilePathsLog);
        Assert.Equal([track3.FilePath], requestedBatch);

        Assert.Equal(3, harness.ViewModel.Tracks.Count);
        Assert.Equal(["01.flac", "02.flac", "03.flac"], harness.ViewModel.Tracks.Select(t => t.FileName).ToArray());
        Assert.Same(secondTrackVm, harness.ViewModel.SelectedTrack);
        Assert.True(secondTrackVm.IsDirty);
        Assert.Equal("Edited Title", secondTrackVm.Title);
        Assert.Equal("1 件のFLACファイルを追加しました（重複 1 件スキップ）", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task DropTracks_MixedFlacAndConvertibleMedia_AppendsFlacAndOpensFlacConversionDialog()
    {
        var track1 = CreateTrack(@"C:\Music\Mix\01.flac", "Track 1", "Mix");
        var mp3Item = new ConvertibleMediaItem(@"C:\Music\Mix\02.mp3", MediaSourceKind.ConvertibleAudio, @"C:\Music\Mix");
        var mp4Item = new ConvertibleMediaItem(@"C:\Music\Mix\03.mp4", MediaSourceKind.ConvertibleVideo, @"C:\Music\Mix");

        using var harness = CreateHarness(
            availableTracks: [track1],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [track1.FilePath],
                ConvertibleItems = [mp3Item, mp4Item],
                ConvertibleMediaFilePaths = [mp3Item.FilePath, mp4Item.FilePath],
                ValidSourcePaths = [@"C:\Music\Mix"]
            });

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\Mix"]);

        Assert.Single(harness.ViewModel.Tracks);
        Assert.Equal([mp3Item, mp4Item], harness.ViewModel.LastDroppedConvertibleItems);
        Assert.Equal(1, harness.DialogService.FlacConversionCallCount);
        Assert.NotNull(harness.DialogService.LastFlacConversionContext);
        Assert.Equal([mp3Item, mp4Item], harness.DialogService.LastFlacConversionContext!.InitialItems);
        Assert.Equal(
            "1 件のFLACファイルを追加しました（非FLACの音声・動画 2 件はスキップしました）",
            harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task DropTracks_OnlyConvertibleMedia_OpensFlacConversionDialogAndNotifiesDetectionWhenCanceled()
    {
        var wavItem = new ConvertibleMediaItem(@"C:\Music\Wav\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music\Wav");

        using var harness = CreateHarness(
            availableTracks: [],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [],
                ConvertibleItems = [wavItem],
                ConvertibleMediaFilePaths = [wavItem.FilePath],
                ValidSourcePaths = [@"C:\Music\Wav"]
            });

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\Wav"]);

        Assert.Empty(harness.ViewModel.Tracks);
        Assert.Equal([wavItem], harness.ViewModel.LastDroppedConvertibleItems);
        Assert.Equal(1, harness.DialogService.FlacConversionCallCount);
        Assert.Equal([wavItem], harness.DialogService.LastFlacConversionContext!.InitialItems);
        Assert.Equal(
            "追加対象のFLACファイルはありません（非FLACの音声・動画ファイル 1 件を検出）",
            harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task DropTracks_ConvertibleMedia_WhenConversionSucceedsWithAutoAppend_AppendsConvertedFlacTracks()
    {
        var wavItem = new ConvertibleMediaItem(@"C:\Music\Wav\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music\Wav");
        var convertedTrack = CreateTrack(@"C:\Music\Wav\01.flac", "Converted Track 1", "Wav Album");

        using var harness = CreateHarness(
            availableTracks: [convertedTrack],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [],
                ConvertibleItems = [wavItem],
                ConvertibleMediaFilePaths = [wavItem.FilePath],
                ValidSourcePaths = [@"C:\Music\Wav"]
            });

        harness.DialogService.NextFlacConversionResult = new FlacConversionDialogResult(
            ConvertedFlacPathsToAppend: [convertedTrack.FilePath],
            AutoAppendEnabled: true,
            TotalConvertedCount: 1,
            TotalSkippedCount: 0,
            TotalFailedCount: 0,
            TotalDeletedSourceCount: 1);

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\Wav"]);

        var loadedTrack = Assert.Single(harness.ViewModel.Tracks);
        Assert.Equal("01.flac", loadedTrack.FileName);
        Assert.Same(loadedTrack, harness.ViewModel.SelectedTrack);
        Assert.Contains("FLAC変換完了（成功 1 件・元削除 1 件）", harness.ViewModel.StatusMessage);
        Assert.Contains("1 件のFLACファイルを追加しました", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task DropTracks_ConvertibleMedia_WhenConversionSucceedsWithoutAutoAppend_UpdatesStatusWithoutAppending()
    {
        var wavItem = new ConvertibleMediaItem(@"C:\Music\Wav\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music\Wav");
        var convertedTrack = CreateTrack(@"C:\Music\Wav\01.flac", "Converted Track 1", "Wav Album");

        using var harness = CreateHarness(
            availableTracks: [convertedTrack],
            classificationResult: new DroppedMediaClassificationResult
            {
                FlacFilePaths = [],
                ConvertibleItems = [wavItem],
                ConvertibleMediaFilePaths = [wavItem.FilePath],
                ValidSourcePaths = [@"C:\Music\Wav"]
            });

        harness.DialogService.NextFlacConversionResult = new FlacConversionDialogResult(
            ConvertedFlacPathsToAppend: [],
            AutoAppendEnabled: false,
            TotalConvertedCount: 1,
            TotalSkippedCount: 0,
            TotalFailedCount: 0,
            TotalDeletedSourceCount: 0);

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\Wav"]);

        Assert.Empty(harness.ViewModel.Tracks);
        Assert.Equal("FLAC変換が完了しました（成功 1 件）", harness.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task OpenFlacConversionCommand_WhenTrackListIsEmpty_OpensDialogWithEmptyItemsAndAppendsConvertedTracks()
    {
        var convertedTrack = CreateTrack(@"C:\Music\Out\Converted.flac", "Converted", "Album");

        using var harness = CreateHarness(
            availableTracks: [convertedTrack],
            classificationResult: new DroppedMediaClassificationResult());

        Assert.True(harness.ViewModel.OpenFlacConversionCommand.CanExecute(null));
        harness.DialogService.NextFlacConversionResult = new FlacConversionDialogResult(
            ConvertedFlacPathsToAppend: [convertedTrack.FilePath],
            AutoAppendEnabled: true,
            TotalConvertedCount: 1,
            TotalSkippedCount: 0,
            TotalFailedCount: 0,
            TotalDeletedSourceCount: 0);

        await harness.ViewModel.OpenFlacConversionCommand.ExecuteAsync(null);

        Assert.Equal(1, harness.DialogService.FlacConversionCallCount);
        Assert.Empty(harness.DialogService.LastFlacConversionContext!.InitialItems);
        Assert.Single(harness.ViewModel.Tracks);
        Assert.Equal("Converted.flac", harness.ViewModel.Tracks[0].FileName);
    }

    [Fact]
    public async Task DropTracks_OnlyUnsupportedFiles_ShowsUnsupportedStatusMessage()
    {
        using var harness = CreateHarness(
            availableTracks: [],
            classificationResult: new DroppedMediaClassificationResult
            {
                UnsupportedFileCount = 2,
                ValidSourcePaths = [@"C:\Music\cover.jpg", @"C:\Music\notes.txt"]
            });

        await harness.ViewModel.DropTracksCommand.ExecuteAsync([@"C:\Music\cover.jpg", @"C:\Music\notes.txt"]);

        Assert.Empty(harness.ViewModel.Tracks);
        Assert.Empty(harness.ViewModel.LastDroppedConvertibleItems);
        Assert.Equal(0, harness.DialogService.FlacConversionCallCount);
        Assert.Equal(
            "ドロップされた項目に対象のFLAC／音声・動画ファイルが含まれていません",
            harness.ViewModel.StatusMessage);
    }

    private static FlacTrack CreateTrack(string filePath, string title, string album)
    {
        return new FlacTrack
        {
            FilePath = filePath,
            FileName = System.IO.Path.GetFileName(filePath),
            Title = title,
            Artist = "Sample Artist",
            Album = album,
            AlbumArtist = "Sample Artist",
            Year = 2026,
            Duration = TimeSpan.FromMinutes(3)
        };
    }

    private static TestHarness CreateHarness(
        IReadOnlyList<FlacTrack> availableTracks,
        DroppedMediaClassificationResult classificationResult)
    {
        var flacTagService = new FakeFlacTagService(availableTracks);
        var classifierService = new FakeMediaPathClassifierService { NextResult = classificationResult };
        var dialogService = new FakeDialogService();
        var audioPlayerService = new FakeAudioPlayerService();

        var viewModel = new MainWindowViewModel(
            flacTagService: flacTagService,
            fileDialogService: new FakeFileDialogService(),
            dialogService: dialogService,
            artworkService: new FakeArtworkService(),
            clipboardService: new FakeClipboardService(),
            tsvPasteService: new TsvPasteService(),
            textSearchReplaceService: new TextSearchReplaceService(),
            appSettingsService: new FakeAppSettingsService(),
            customTagDefinitionService: new FakeCustomTagDefinitionService(),
            audioPlayerService: audioPlayerService,
            mediaPathClassifierService: classifierService);

        return new TestHarness(viewModel, flacTagService, classifierService, dialogService, audioPlayerService);
    }

    private sealed class TestHarness(
        MainWindowViewModel viewModel,
        FakeFlacTagService flacTagService,
        FakeMediaPathClassifierService classifierService,
        FakeDialogService dialogService,
        FakeAudioPlayerService audioPlayerService) : IDisposable
    {
        public MainWindowViewModel ViewModel { get; } = viewModel;
        public FakeFlacTagService FlacTagService { get; } = flacTagService;
        public FakeMediaPathClassifierService ClassifierService { get; } = classifierService;
        public FakeDialogService DialogService { get; } = dialogService;

        public void Dispose()
        {
            ViewModel.Dispose();
            audioPlayerService.Dispose();
        }
    }

    private sealed class FakeMediaPathClassifierService : IMediaPathClassifierService
    {
        public DroppedMediaClassificationResult NextResult { get; set; } = new();

        public Task<DroppedMediaClassificationResult> ClassifyPathsAsync(
            IEnumerable<string> paths,
            bool includeSubdirectories = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(NextResult);
    }

    private sealed class FakeFlacTagService(IReadOnlyList<FlacTrack> availableTracks) : IFlacTagService
    {
        public List<IReadOnlyList<string>> RequestedFilePathsLog { get; } = [];

        public Task<FlacTrack> LoadTrackAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(availableTracks.First(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase)));

        public Task<TrackLoadResult> LoadTracksFromFilesAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default)
        {
            var requested = filePaths.ToList();
            RequestedFilePathsLog.Add(requested);
            var matched = availableTracks
                .Where(t => requested.Any(p => string.Equals(p, t.FilePath, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            return Task.FromResult(new TrackLoadResult { Tracks = matched });
        }

        public Task<TrackLoadResult> LoadTracksFromFolderAsync(
            string folderPath,
            bool includeSubdirectories = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = availableTracks });

        public Task<FlacTrack> SaveTrackAsync(FlacTrack track, CancellationToken cancellationToken = default) =>
            Task.FromResult(track);

        public Task<TrackSaveResult> SaveTracksAsync(IEnumerable<FlacTrack> tracks, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackSaveResult());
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

    private sealed class FakeDialogService : IDialogService
    {
        public int FlacConversionCallCount { get; private set; }
        public FlacConversionDialogContext? LastFlacConversionContext { get; private set; }
        public FlacConversionDialogResult? NextFlacConversionResult { get; set; }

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

        public Task<FlacConversionDialogResult?> ShowFlacConversionAsync(FlacConversionDialogContext context)
        {
            FlacConversionCallCount++;
            LastFlacConversionContext = context;
            return Task.FromResult(NextFlacConversionResult);
        }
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
