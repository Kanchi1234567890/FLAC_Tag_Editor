using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Interfaces;
using FLAC_Tag_Editor.ViewModels;
using Xunit;

namespace FLAC_Tag_Editor.Tests.ViewModels;

public sealed class FlacConversionDialogViewModelTests
{
    [Fact]
    public async Task LoadSettingsAsync_RestoresSavedOptions_WhileAlwaysResettingDeleteSourceAfterConversionToFalse()
    {
        var savedSettings = AppSettings.CreateDefault();
        savedSettings.FlacConversion = new FlacConversionSettings
        {
            CompressionLevel = 10,
            BitDepthMode = nameof(FlacConversionBitDepthMode.Bit24),
            SampleRateMode = nameof(FlacConversionSampleRateMode.Hz96000),
            ConflictMode = nameof(FlacConversionConflictMode.RenameWithNumber),
            ApplyReplayGain = true,
            SourceDeletionMode = nameof(FlacSourceDeletionMode.PermanentDelete),
            AutoAppendToTrackList = false
        };

        using var harness = CreateHarness(
            initialItems: [new ConvertibleMediaItem(@"C:\Music\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music")],
            initialSettings: savedSettings);

        // 起動直後も OFF だが、仮に ON になっていても LoadSettingsAsync で必ず OFF へ強制リセットされること
        harness.ViewModel.DeleteSourceAfterConversion = true;

        await harness.ViewModel.LoadSettingsAsync();

        Assert.False(harness.ViewModel.DeleteSourceAfterConversion);
        Assert.Equal(10, harness.ViewModel.SelectedCompressionLevelOption.Level);
        Assert.Equal(FlacConversionBitDepthMode.Bit24, harness.ViewModel.SelectedBitDepthOption.Mode);
        Assert.Equal(FlacConversionSampleRateMode.Hz96000, harness.ViewModel.SelectedSampleRateOption.Mode);
        Assert.Equal(FlacConversionConflictMode.RenameWithNumber, harness.ViewModel.SelectedConflictModeOption.Mode);
        Assert.True(harness.ViewModel.ApplyReplayGain);
        Assert.Equal(FlacSourceDeletionMode.PermanentDelete, harness.ViewModel.SelectedSourceDeletionModeOption.Mode);
        Assert.False(harness.ViewModel.AutoAppendToTrackList);
    }

    [Fact]
    public async Task DropItems_AndPlannedOutputUpdates_DeduplicatesItemsAndUpdatesOutputDirectories()
    {
        var wav1 = new ConvertibleMediaItem(@"C:\Music\AlbumA\Sub\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music\AlbumA");
        var mp4 = new ConvertibleMediaItem(@"C:\Videos\Live\02.mp4", MediaSourceKind.ConvertibleVideo, @"C:\Videos\Live");

        using var harness = CreateHarness(initialItems: [wav1]);
        Assert.Single(harness.ViewModel.Items);
        Assert.Null(harness.ViewModel.BuildDialogResult());

        harness.ClassifierService.NextResult = new DroppedMediaClassificationResult
        {
            ConvertibleItems = [wav1, mp4],
            FlacFilePaths = [@"C:\Music\Already.flac"]
        };

        await harness.ViewModel.DropItemsCommand.ExecuteAsync([wav1.FilePath, mp4.FilePath, @"C:\Music\Already.flac"]);

        // 重複 wav1 はスキップされ、新規 mp4 のみ追加されて合計 2 件になること
        Assert.Equal(2, harness.ViewModel.Items.Count);

        // 任意の出力先フォルダへ切り替え -> 2つの異なるルートフォルダからの入力なので各ルートフォルダ名付きでサブフォルダ維持される
        harness.ViewModel.IsSameAsSourceOutput = false;
        harness.ViewModel.IsCustomDirectoryOutput = true;
        harness.ViewModel.CustomOutputDirectory = @"D:\OutFlac";

        Assert.Equal(
            Path.GetFullPath(@"D:\OutFlac\AlbumA\Sub"),
            harness.ViewModel.Items[0].OutputDirectoryDisplay);
        Assert.Equal(
            Path.GetFullPath(@"D:\OutFlac\Live"),
            harness.ViewModel.Items[1].OutputDirectoryDisplay);
    }

    [Fact]
    public async Task StartConversionCommand_ExecutesConversionAndBuildsDialogResultRespectingAutoAppend()
    {
        var item1 = new ConvertibleMediaItem(@"C:\Music\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music");
        var item2 = new ConvertibleMediaItem(@"C:\Music\02.mp3", MediaSourceKind.ConvertibleAudio, @"C:\Music");

        using var harness = CreateHarness(initialItems: [item1, item2]);
        await harness.ViewModel.LoadSettingsAsync();

        harness.ViewModel.DeleteSourceAfterConversion = true;
        await harness.ViewModel.StartConversionCommand.ExecuteAsync(null);

        Assert.Equal(1, harness.ConversionService.ConvertCallCount);
        Assert.True(harness.ConversionService.LastOptions!.DeleteSourceAfterConversion);
        Assert.Equal(100.0, harness.ViewModel.ProgressPercent);
        Assert.Equal("4 / 4 (100%)", harness.ViewModel.ProgressCountText);
        Assert.All(harness.ViewModel.Items, row =>
        {
            Assert.Equal(FlacConversionItemStatus.Converted, row.Status);
            Assert.True(row.IsSourceDeleted);
        });

        // 元ファイル削除済みのため、全件完了＋削除済み後は再実行不可になること
        Assert.False(harness.ViewModel.StartConversionCommand.CanExecute(null));

        var resultAutoAppend = harness.ViewModel.BuildDialogResult();
        Assert.NotNull(resultAutoAppend);
        Assert.True(resultAutoAppend!.AutoAppendEnabled);
        Assert.Equal(2, resultAutoAppend.TotalConvertedCount);
        Assert.Equal(2, resultAutoAppend.TotalDeletedSourceCount);
        Assert.Equal([@"C:\Music\01.flac", @"C:\Music\02.flac"], resultAutoAppend.ConvertedFlacPathsToAppend);

        // 自動追加を OFF に切り替えた場合は ConvertedFlacPathsToAppend が空リストになること
        harness.ViewModel.AutoAppendToTrackList = false;
        var resultNoAppend = harness.ViewModel.BuildDialogResult();
        Assert.NotNull(resultNoAppend);
        Assert.False(resultNoAppend!.AutoAppendEnabled);
        Assert.Empty(resultNoAppend.ConvertedFlacPathsToAppend);
        Assert.Equal(2, resultNoAppend.TotalConvertedCount);
    }

    [Theory]
    [InlineData(false, false, "2 / 2 (100%)")]
    [InlineData(true, false, "4 / 4 (100%)")]
    [InlineData(true, true, "6 / 6 (100%)")]
    public async Task StartConversionCommand_WithReplayGainAndDeletionCombinations_AlwaysCompletesAt100PercentText(
        bool applyReplayGain,
        bool deleteSource,
        string expectedProgressCountText)
    {
        var item1 = new ConvertibleMediaItem(@"C:\Music\01.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music");
        var item2 = new ConvertibleMediaItem(@"C:\Music\02.wav", MediaSourceKind.ConvertibleAudio, @"C:\Music");

        using var harness = CreateHarness(initialItems: [item1, item2]);
        await harness.ViewModel.LoadSettingsAsync();

        harness.ViewModel.ApplyReplayGain = applyReplayGain;
        harness.ViewModel.DeleteSourceAfterConversion = deleteSource;

        await harness.ViewModel.StartConversionCommand.ExecuteAsync(null);

        Assert.Equal(100.0, harness.ViewModel.ProgressPercent);
        Assert.Equal(expectedProgressCountText, harness.ViewModel.ProgressCountText);
    }

    private static TestHarness CreateHarness(
        IReadOnlyList<ConvertibleMediaItem> initialItems,
        AppSettings? initialSettings = null)
    {
        var conversionService = new FakeFlacConversionService();
        var classifierService = new FakeMediaPathClassifierService();
        var fileDialogService = new FakeFileDialogService();
        var appSettingsService = new FakeAppSettingsService(initialSettings ?? AppSettings.CreateDefault());

        var viewModel = new FlacConversionDialogViewModel(
            new FlacConversionDialogContext(initialItems, string.Empty),
            conversionService,
            classifierService,
            fileDialogService,
            appSettingsService);

        return new TestHarness(viewModel, conversionService, classifierService, appSettingsService);
    }

    private sealed class TestHarness(
        FlacConversionDialogViewModel viewModel,
        FakeFlacConversionService conversionService,
        FakeMediaPathClassifierService classifierService,
        FakeAppSettingsService appSettingsService) : IDisposable
    {
        public FlacConversionDialogViewModel ViewModel { get; } = viewModel;
        public FakeFlacConversionService ConversionService { get; } = conversionService;
        public FakeMediaPathClassifierService ClassifierService { get; } = classifierService;
        public FakeAppSettingsService AppSettingsService { get; } = appSettingsService;

        public void Dispose() => ViewModel.Dispose();
    }

    private sealed class FakeFlacConversionService : IFlacConversionService
    {
        public int ConvertCallCount { get; private set; }
        public FlacConversionOptions? LastOptions { get; private set; }

        public Task<FfmpegValidationResult> ValidateFfmpegAsync(string? configuredPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FfmpegValidationResult(true, @"C:\ffmpeg\ffmpeg.exe", "ffmpeg version 7.1", null, true));

        public Task<FlacConversionBatchResult> ConvertAsync(
            IReadOnlyList<ConvertibleMediaItem> items,
            FlacConversionOptions options,
            IProgress<FlacConversionProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            ConvertCallCount++;
            LastOptions = options;
            var totalSteps = FlacConversionRules.CalculateTotalProgressSteps(items.Count, options);

            var results = items.Select((item, idx) =>
            {
                var outPath = Path.ChangeExtension(item.FilePath, ".flac");
                return new FlacConversionItemResult
                {
                    ItemIndex = idx,
                    SourceFilePath = item.FilePath,
                    SourceKind = item.Kind,
                    Status = FlacConversionItemStatus.Converted,
                    OutputFlacPath = outPath,
                    EncodedBitsPerSample = 16,
                    EncodedSampleRateHz = 44_100,
                    ReplayGainApplied = options.ApplyReplayGain,
                    SourceDeleted = options.DeleteSourceAfterConversion
                };
            }).ToList();

            var deletedCount = options.DeleteSourceAfterConversion ? results.Count : 0;
            return Task.FromResult(new FlacConversionBatchResult(
                results,
                @"C:\ffmpeg\ffmpeg.exe",
                ConvertedCount: results.Count,
                SkippedCount: 0,
                FailedCount: 0,
                DeletedSourceCount: deletedCount,
                TotalSteps: totalSteps));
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

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<string?> OpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenFlacFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyList<string>> OpenConvertibleMediaFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenImageFileAsync(string title) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<string>> OpenImageFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<string?> OpenFfmpegExecutableAsync(string title) => Task.FromResult<string?>(null);
    }

    private sealed class FakeAppSettingsService(AppSettings settings) : IAppSettingsService
    {
        public AppSettings Current { get; private set; } = settings;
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
