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

public sealed class FilenameFormatDialogViewModelTests
{
    [Fact]
    public void Constructor_RespectsPreferSelectedTracksAndAllowsScopeSwitching()
    {
        var tracks = new[]
        {
            CreateInput("01.flac", 1, "Song One", "Artist A"),
            CreateInput("02.flac", 2, "Song Two", "Artist A")
        };

        var multiSelectContext = new FilenameFormatDialogContext(
            AllTracks: tracks,
            SelectedTrackPaths: [tracks[0].OriginalFilePath],
            PreferSelectedTracks: true,
            CustomTagDefinitions: []);

        var vmSelected = new FilenameFormatDialogViewModel(multiSelectContext);
        Assert.True(vmSelected.UseSelectedTracks);
        Assert.False(vmSelected.UseAllTracks);
        Assert.Single(vmSelected.PreviewItems);

        vmSelected.UseAllTracks = true;
        Assert.False(vmSelected.UseSelectedTracks);
        Assert.Equal(2, vmSelected.PreviewItems.Count);

        var singleSelectContext = new FilenameFormatDialogContext(
            AllTracks: tracks,
            SelectedTrackPaths: [tracks[0].OriginalFilePath],
            PreferSelectedTracks: false,
            CustomTagDefinitions: []);

        var vmAll = new FilenameFormatDialogViewModel(singleSelectContext);
        Assert.False(vmAll.UseSelectedTracks);
        Assert.True(vmAll.UseAllTracks);
        Assert.Equal(2, vmAll.PreviewItems.Count);
    }

    [Fact]
    public void SegmentBuilder_AddMoveEditZeroPadAndRemove_UpdatesPreviewRealtime()
    {
        var track = CreateInput(
            "OriginalBase.flac",
            trackNumber: 5,
            title: "My:Title",
            artist: "My/Artist",
            customTags: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["LYRICIST"] = "Writer"
            });

        var context = new FilenameFormatDialogContext(
            AllTracks: [track],
            SelectedTrackPaths: [],
            PreferSelectedTracks: false,
            CustomTagDefinitions: [new CustomTagDefinition("LYRICIST", "作詞者", IsVisible: true)]);

        var vm = new FilenameFormatDialogViewModel(context);
        vm.ClearSegmentsCommand.Execute(null);
        Assert.Empty(vm.Segments);
        Assert.False(vm.CanApply);

        // [TrackNo.] + " - " + [作詞者] + "_" + [Filename]
        vm.SelectedStandardTagOption = vm.StandardTagOptions.Single(o => o.Kind == FilenameStandardTagKind.TrackNumber);
        vm.AddStandardTagSegmentCommand.Execute(null);

        vm.NewLiteralText = " - ";
        vm.AddLiteralSegmentCommand.Execute(null);

        vm.SelectedCustomTagOption = vm.CustomTagOptions.Single(o => o.Key == "LYRICIST");
        vm.AddCustomTagSegmentCommand.Execute(null);

        vm.NewLiteralText = "_";
        vm.AddLiteralSegmentCommand.Execute(null);

        vm.SelectedStandardTagOption = vm.StandardTagOptions.Single(o => o.Kind == FilenameStandardTagKind.FileName);
        vm.AddStandardTagSegmentCommand.Execute(null);

        Assert.Equal("[作詞者]", vm.Segments[2].TagDisplayText);
        Assert.Equal("05 - Writer_OriginalBase.flac", vm.PreviewItems[0].AfterFileName);

        // ゼロ埋め桁数を 3 桁へ変更
        vm.Segments[0].SelectedZeroPadOption = vm.Segments[0].ZeroPadOptions.Single(o => o.Digits == 3);
        Assert.Equal("005 - Writer_OriginalBase.flac", vm.PreviewItems[0].AfterFileName);

        // 末尾の [Filename] を 1 つ左へ移動して削除などの操作検証
        Assert.True(vm.Segments[4].CanMoveLeft);
        Assert.False(vm.Segments[4].CanMoveRight);
        vm.Segments[4].MoveLeftCommand.Execute(null);
        Assert.Equal("005 - WriterOriginalBase_.flac", vm.PreviewItems[0].AfterFileName);

        vm.Segments[4].RemoveCommand.Execute(null);
        Assert.Equal("005 - WriterOriginalBase.flac", vm.PreviewItems[0].AfterFileName);
    }

    [Fact]
    public async Task PresetCrud_CreateUpdateSwitchAndDelete_PersistsToService()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-dialog-presets-{Guid.NewGuid():N}");
        var presetPath = Path.Combine(tempDir, "filename_formats.toml");

        try
        {
            using var service = new FilenameFormatPresetService(presetPath);
            var context = new FilenameFormatDialogContext(
                AllTracks: [CreateInput("01.flac", 1, "Title", "Artist")],
                SelectedTrackPaths: [],
                PreferSelectedTracks: false,
                CustomTagDefinitions: []);

            var vm = new FilenameFormatDialogViewModel(context, service);
            await vm.LoadPresetsAsync();
            var initialCount = vm.Presets.Count;

            // 新規プリセット作成
            vm.ClearSegmentsCommand.Execute(null);
            vm.SelectedStandardTagOption = vm.StandardTagOptions.Single(o => o.Kind == FilenameStandardTagKind.Title);
            vm.AddStandardTagSegmentCommand.Execute(null);
            vm.PresetNameInput = "タイトルのみ";

            await vm.SaveAsNewPresetCommand.ExecuteAsync(null);
            Assert.Equal(initialCount + 1, vm.Presets.Count);
            Assert.Equal("タイトルのみ", vm.SelectedPreset?.Name);
            Assert.False(vm.IsCurrentPresetModified);

            // 上書き保存（名前変更＋セグメント追加）
            vm.NewLiteralText = "_edit";
            vm.AddLiteralSegmentCommand.Execute(null);
            vm.PresetNameInput = "タイトル編集版";
            Assert.True(vm.IsCurrentPresetModified);

            await vm.UpdateSelectedPresetCommand.ExecuteAsync(null);
            Assert.Equal("タイトル編集版", vm.SelectedPreset?.Name);
            Assert.False(vm.IsCurrentPresetModified);

            // 別インスタンスで再読み込み検証
            var vmReloaded = new FilenameFormatDialogViewModel(context, service);
            await vmReloaded.LoadPresetsAsync();
            Assert.Equal("タイトル編集版", vmReloaded.SelectedPreset?.Name);
            Assert.Equal("Title_edit.flac", vmReloaded.PreviewItems[0].AfterFileName);

            // 削除検証
            await vmReloaded.DeleteSelectedPresetCommand.ExecuteAsync(null);
            Assert.Equal(initialCount, vmReloaded.Presets.Count);
            Assert.DoesNotContain(vmReloaded.Presets, p => p.Name == "タイトル編集版");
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
    public async Task ApplyCommand_SkipsWarningRowsAndReturnsApplicableReplacementsOnly()
    {
        var tracks = new[]
        {
            CreateInput("01 - Song A.flac", 1, "Song A", "Artist"), // 変更なし
            CreateInput("Track2.flac", 2, "Valid Title", "Artist"), // 置換可 -> 02 - Valid Title.flac
            CreateInput("Track3.flac", 3, "Dup", "Artist"),         // 重複警告 -> 03 - Dup.flac? TrackNumber同じにする
            CreateInput("Track4.flac", 3, "Dup", "Artist")          // 重複警告 -> 03 - Dup.flac
        };

        var context = new FilenameFormatDialogContext(
            AllTracks: tracks,
            SelectedTrackPaths: [],
            PreferSelectedTracks: false,
            CustomTagDefinitions: []);

        var vm = new FilenameFormatDialogViewModel(context);
        FilenameFormatDialogResult? capturedResult = null;
        vm.CloseRequested += result => capturedResult = result;

        Assert.Equal(1, vm.ApplicableCount);
        Assert.Equal(2, vm.WarningCount);
        Assert.Equal(1, vm.UnchangedCount);
        Assert.True(vm.CanApply);

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.NotNull(capturedResult);
        var singleReplacement = Assert.Single(capturedResult!.Replacements);
        Assert.Equal(tracks[1].OriginalFilePath, singleReplacement.OriginalFilePath);
        Assert.Equal("02 - Valid Title.flac", singleReplacement.NewFileName);
        Assert.Equal(2, capturedResult.SkippedWarningCount);
        Assert.Equal(1, capturedResult.UnchangedCount);
    }

    [Fact]
    public async Task MainWindowViewModel_OpenFilenameFormatReplaceCommand_AppliesResultAsUnsavedChanges()
    {
        var flacTracks = new[]
        {
            new FlacTrack
            {
                FilePath = @"C:\Music\Album\raw1.flac",
                FileName = "raw1.flac",
                TrackNumber = 1,
                Title = "Original Title 1",
                Artist = "Artist 1"
            },
            new FlacTrack
            {
                FilePath = @"C:\Music\Album\raw2.flac",
                FileName = "raw2.flac",
                TrackNumber = 2,
                Title = "Original Title 2",
                Artist = "Artist 2"
            }
        };

        FilenameFormatDialogContext? receivedContext = null;
        var dialogService = new StubFilenameDialogService(ctx =>
        {
            receivedContext = ctx;
            var vm = new FilenameFormatDialogViewModel(ctx);
            FilenameFormatDialogResult? dialogResult = null;
            vm.CloseRequested += r => dialogResult = r;
            vm.ApplyCommand.Execute(null);
            return Task.FromResult(dialogResult);
        });

        using var audioPlayer = new StubAudioPlayerService();
        using var mainVm = new MainWindowViewModel(
            flacTagService: new StubFlacTagService(flacTracks),
            fileDialogService: new StubFileDialogService(@"C:\Music\Album"),
            dialogService: dialogService,
            artworkService: new StubArtworkService(),
            clipboardService: new StubClipboardService(),
            tsvPasteService: new TsvPasteService(),
            textSearchReplaceService: new TextSearchReplaceService(),
            appSettingsService: new StubAppSettingsService(),
            customTagDefinitionService: new StubCustomTagDefinitionService(),
            audioPlayerService: audioPlayer,
            mediaPathClassifierService: new MediaPathClassifierService());

        await mainVm.OpenFolderCommand.ExecuteAsync(null);

        // 未保存のタイトル編集もダイアログ入力に反映されることを確認
        mainVm.Tracks[0].Title = "Edited Title / Part 1";

        await mainVm.OpenFilenameFormatReplaceCommand.ExecuteAsync(null);

        Assert.NotNull(receivedContext);
        Assert.False(receivedContext!.PreferSelectedTracks);
        Assert.Equal("01 - Edited Title ／ Part 1.flac", mainVm.Tracks[0].FileName);
        Assert.Equal("02 - Original Title 2.flac", mainVm.Tracks[1].FileName);
        Assert.True(mainVm.Tracks[0].IsDirty);
        Assert.True(mainVm.Tracks[1].IsDirty);
        Assert.Equal(2, mainVm.DirtyTrackCount);
        Assert.Contains("2 件のファイル名を書式置換しました（未保存）", mainVm.StatusMessage);
    }

    private static FilenameFormatTrackInput CreateInput(
        string fileName,
        uint trackNumber,
        string title,
        string artist,
        IReadOnlyDictionary<string, string>? customTags = null)
    {
        return new FilenameFormatTrackInput
        {
            OriginalFilePath = $@"C:\Music\Album\{fileName}",
            DirectoryPath = @"C:\Music\Album",
            CurrentFileName = fileName,
            TrackNumber = trackNumber,
            Title = title,
            Artist = artist,
            Album = "Sample Album",
            AlbumArtist = artist,
            Year = 2026,
            CustomTags = customTags ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };
    }

    private sealed class StubFilenameDialogService(
        Func<FilenameFormatDialogContext, Task<FilenameFormatDialogResult?>> handler) : IDialogService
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
            handler(context);

        public Task<FlacConversionDialogResult?> ShowFlacConversionAsync(FlacConversionDialogContext context) =>
            Task.FromResult<FlacConversionDialogResult?>(null);
    }

    private sealed class StubFlacTagService(IReadOnlyList<FlacTrack> tracks) : IFlacTagService
    {
        public Task<FlacTrack> LoadTrackAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(tracks.First(t => string.Equals(t.FilePath, filePath, StringComparison.OrdinalIgnoreCase)));

        public Task<TrackLoadResult> LoadTracksFromFilesAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracks });

        public Task<TrackLoadResult> LoadTracksFromFolderAsync(
            string folderPath,
            bool includeSubdirectories = true,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackLoadResult { Tracks = tracks });

        public Task<FlacTrack> SaveTrackAsync(FlacTrack track, CancellationToken cancellationToken = default) =>
            Task.FromResult(track);

        public Task<TrackSaveResult> SaveTracksAsync(IEnumerable<FlacTrack> toSave, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrackSaveResult { SavedTracks = toSave.ToList() });
    }

    private sealed class StubFileDialogService(string folderPath) : IFileDialogService
    {
        public Task<string?> OpenFolderAsync(string title) => Task.FromResult<string?>(folderPath);
        public Task<IReadOnlyList<string>> OpenFlacFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> OpenConvertibleMediaFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenImageFileAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenImageFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenFfmpegExecutableAsync(string title) => Task.FromResult<string?>(null);
    }

    private sealed class StubArtworkService : IArtworkService
    {
        public Task<ArtworkImage> LoadFromFileAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> DownloadFromUrlAsync(string imageUrl, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ArtworkImage> ResolveFromDropAsync(ArtworkDropPayload payload, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public Task<string?> GetTextAsync() => Task.FromResult<string?>(null);
    }

    private sealed class StubAppSettingsService : IAppSettingsService
    {
        public string SettingsFilePath => "settings.toml";

        public Task<AppSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettingsLoadResult(AppSettings.CreateDefault(), IsLoadedFromFile: false, HasLoadError: false));

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateAsync(Action<AppSettings> update, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubCustomTagDefinitionService : ICustomTagDefinitionService
    {
        public string DefinitionsFilePath => "custom_tags.toml";

        public Task<CustomTagDefinitionLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CustomTagDefinitionLoadResult([], IsLoadedFromFile: false, HasLoadError: false, SkippedEntryCount: 0));

        public Task SaveAsync(IReadOnlyList<CustomTagDefinition> definitions, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubAudioPlayerService : IAudioPlayerService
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
