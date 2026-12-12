using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using FLAC_Tag_Editor.Services.Interfaces;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class FlacConversionServiceTests : IDisposable
{
    private readonly string _tempDir;

    public FlacConversionServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"flac-tag-editor-conv-svc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ConvertAsync_NormalConversion_WritesViaTempFileCopiesArtworkAndMovesAtomically()
    {
        var sourceWav = CreateDummySourceFile("01 - Song.wav");
        var ffmpeg = new FakeFfmpegProcessService();
        var tagService = new FakeFlacTagService();
        var rgService = new FakeReplayGainService();
        var deletionService = new FakeFileDeletionService();
        var copiedArtworks = new List<(string Source, string Target)>();

        var service = new FlacConversionService(
            ffmpeg,
            tagService,
            rgService,
            deletionService,
            copyEmbeddedArtworks: (src, dst) =>
            {
                copiedArtworks.Add((src, dst));
                return 1;
            });

        var batchResult = await service.ConvertAsync(
            [new ConvertibleMediaItem(sourceWav, MediaSourceKind.ConvertibleAudio, _tempDir)],
            new FlacConversionOptions
            {
                CompressionLevel = 8,
                PreserveArtwork = true,
                DeleteSourceAfterConversion = false
            });

        Assert.Equal(1, batchResult.ConvertedCount);
        Assert.Equal(0, batchResult.FailedCount);
        Assert.Equal(0, batchResult.DeletedSourceCount);

        var itemResult = Assert.Single(batchResult.ItemResults);
        var expectedFlac = Path.Combine(_tempDir, "01 - Song.flac");
        Assert.Equal(FlacConversionItemStatus.Converted, itemResult.Status);
        Assert.Equal(expectedFlac, itemResult.OutputFlacPath);
        Assert.True(File.Exists(expectedFlac));
        Assert.True(File.Exists(sourceWav));
        Assert.Single(copiedArtworks);
        Assert.Empty(deletionService.DeletedFiles);

        // 一時ファイル (.flactageditor_conv_*.tmp.flac) が残っていないこと
        Assert.Empty(Directory.EnumerateFiles(_tempDir, "*.tmp.flac"));
    }

    [Fact]
    public async Task ConvertAsync_ConflictModes_SkipRenameWithNumberAndOverwriteBehaveExpectedly()
    {
        var sourceWav = CreateDummySourceFile("Track.wav");
        var existingFlac = Path.Combine(_tempDir, "Track.flac");
        await File.WriteAllBytesAsync(existingFlac, [0xAA, 0xBB, 0xCC]);

        var ffmpeg = new FakeFfmpegProcessService();
        var deletionService = new FakeFileDeletionService();
        var service = new FlacConversionService(
            ffmpeg,
            new FakeFlacTagService(),
            new FakeReplayGainService(),
            deletionService,
            copyEmbeddedArtworks: static (_, _) => 0);

        // 1) Skip: 既存 .flac を保護し、元ファイル削除 ON でも絶対に元ファイルを消さない
        var skipResult = await service.ConvertAsync(
            [new ConvertibleMediaItem(sourceWav, MediaSourceKind.ConvertibleAudio, _tempDir)],
            new FlacConversionOptions
            {
                ConflictMode = FlacConversionConflictMode.Skip,
                DeleteSourceAfterConversion = true
            });

        Assert.Equal(0, skipResult.ConvertedCount);
        Assert.Equal(1, skipResult.SkippedCount);
        Assert.Equal(0, skipResult.DeletedSourceCount);
        Assert.Empty(deletionService.DeletedFiles);
        Assert.Equal([0xAA, 0xBB, 0xCC], await File.ReadAllBytesAsync(existingFlac));

        // 2) RenameWithNumber: Track (1).flac として出力される
        var renameResult = await service.ConvertAsync(
            [new ConvertibleMediaItem(sourceWav, MediaSourceKind.ConvertibleAudio, _tempDir)],
            new FlacConversionOptions
            {
                ConflictMode = FlacConversionConflictMode.RenameWithNumber,
                DeleteSourceAfterConversion = false
            });

        var numberedFlac = Path.Combine(_tempDir, "Track (1).flac");
        Assert.Equal(1, renameResult.ConvertedCount);
        Assert.Equal(numberedFlac, renameResult.ItemResults[0].OutputFlacPath);
        Assert.True(File.Exists(numberedFlac));
        Assert.Equal([0xAA, 0xBB, 0xCC], await File.ReadAllBytesAsync(existingFlac));

        // 3) Overwrite: Track.flac を上書きする
        var overwriteResult = await service.ConvertAsync(
            [new ConvertibleMediaItem(sourceWav, MediaSourceKind.ConvertibleAudio, _tempDir)],
            new FlacConversionOptions
            {
                ConflictMode = FlacConversionConflictMode.Overwrite,
                DeleteSourceAfterConversion = false
            });

        Assert.Equal(1, overwriteResult.ConvertedCount);
        Assert.Equal(existingFlac, overwriteResult.ItemResults[0].OutputFlacPath);
        Assert.NotEqual([0xAA, 0xBB, 0xCC], await File.ReadAllBytesAsync(existingFlac));
    }

    [Fact]
    public async Task ConvertAsync_WithReplayGainAndSourceDeletion_DeletesSourceOnlyWhenBothSucceed()
    {
        var sourceOk = CreateDummySourceFile("01 - Good.wav");
        var sourceRgFail = CreateDummySourceFile("02 - RgFail.wav");

        var ffmpeg = new FakeFfmpegProcessService();
        var tagService = new FakeFlacTagService();
        var rgService = new FakeReplayGainService
        {
            FailFileNamePredicate = fileName => fileName.Contains("RgFail", StringComparison.OrdinalIgnoreCase)
        };
        var deletionService = new FakeFileDeletionService();

        var service = new FlacConversionService(
            ffmpeg,
            tagService,
            rgService,
            deletionService,
            copyEmbeddedArtworks: static (_, _) => 0);

        var result = await service.ConvertAsync(
            [
                new ConvertibleMediaItem(sourceOk, MediaSourceKind.ConvertibleAudio, _tempDir),
                new ConvertibleMediaItem(sourceRgFail, MediaSourceKind.ConvertibleAudio, _tempDir)
            ],
            new FlacConversionOptions
            {
                ApplyReplayGain = true,
                ReplayGainMode = ReplayGainCalculationMode.TrackAndAlbum,
                DeleteSourceAfterConversion = true,
                SourceDeletionMode = FlacSourceDeletionMode.RecycleBin
            });

        // 1曲目は変換 + ReplayGain 保存成功 -> ごみ箱移動が呼ばれる
        Assert.Equal(1, result.ConvertedCount);
        // 2曲目は ReplayGain 解析失敗 -> 失敗扱いとなり、元ファイルは絶対に削除されない！
        Assert.Equal(1, result.FailedCount);
        Assert.Equal(1, result.DeletedSourceCount);

        var deleted = Assert.Single(deletionService.DeletedFiles);
        Assert.Equal(sourceOk, deleted.FilePath);
        Assert.Equal(FlacSourceDeletionMode.RecycleBin, deleted.Mode);
        Assert.True(File.Exists(sourceRgFail));

        // 1曲目の ReplayGain タグが IFlacTagService.SaveTrackAsync 経由で書き込まれていること
        var savedTrack = Assert.Single(tagService.SavedTracks);
        Assert.Contains(savedTrack.CustomTags, t => t.Key == ReplayGainTagKeys.TrackGain);
        Assert.Contains(savedTrack.CustomTags, t => t.Key == ReplayGainTagKeys.AlbumGain);
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(true, false, 6)]
    [InlineData(false, true, 6)]
    [InlineData(true, true, 9)]
    public async Task ConvertAsync_AllOptionCombinations_ReportsMonotonicProgressReaching100Percent(
        bool applyReplayGain,
        bool deleteSource,
        int expectedTotalSteps)
    {
        var runDir = Path.Combine(_tempDir, $"progress-{applyReplayGain}-{deleteSource}");
        Directory.CreateDirectory(runDir);

        var items = Enumerable.Range(1, 3)
            .Select(i =>
            {
                var path = Path.Combine(runDir, $"{i:D2}.wav");
                File.WriteAllBytes(path, [0x52, 0x49, 0x46, 0x46, (byte)i]);
                return new ConvertibleMediaItem(path, MediaSourceKind.ConvertibleAudio, runDir);
            })
            .ToList();

        var service = new FlacConversionService(
            new FakeFfmpegProcessService(),
            new FakeFlacTagService(),
            new FakeReplayGainService(),
            new FakeFileDeletionService(),
            copyEmbeddedArtworks: static (_, _) => 0);

        var reports = new List<FlacConversionProgress>();
        var progress = new CapturingProgress<FlacConversionProgress>(reports);

        var batchResult = await service.ConvertAsync(
            items,
            new FlacConversionOptions
            {
                MaxParallelism = 4,
                ApplyReplayGain = applyReplayGain,
                DeleteSourceAfterConversion = deleteSource
            },
            progress);

        Assert.Equal(expectedTotalSteps, batchResult.TotalSteps);
        Assert.NotEmpty(reports);

        // CompletedSteps が一度も後退（減少）しないこと
        var previousCompleted = 0;
        foreach (var report in reports)
        {
            Assert.Equal(expectedTotalSteps, report.TotalSteps);
            Assert.True(
                report.CompletedSteps >= previousCompleted,
                $"Progress regressed from {previousCompleted} to {report.CompletedSteps} in phase {report.Phase}.");
            previousCompleted = report.CompletedSteps;
        }

        // ViewModel 側で Completed フェーズを無視しても、最終作業フェーズ自体が 100% (expectedTotalSteps) に到達すること
        var nonCompletedReports = reports
            .Where(r => r.Phase != FlacConversionProgressPhase.Completed)
            .ToList();
        Assert.NotEmpty(nonCompletedReports);
        Assert.Equal(expectedTotalSteps, nonCompletedReports[^1].CompletedSteps);
        Assert.Equal(100.0, nonCompletedReports[^1].ProgressPercent, precision: 6);

        // 最終通知は Completed (100%) であること
        Assert.Equal(FlacConversionProgressPhase.Completed, reports[^1].Phase);
        Assert.Equal(expectedTotalSteps, reports[^1].CompletedSteps);
        Assert.Equal(100.0, reports[^1].ProgressPercent, precision: 6);
    }

    [Fact]
    public async Task ConvertAsync_WhenFfmpegFailsOrProducesZeroBytes_CleansUpTempAndNeverDeletesSource()
    {
        var sourceFailExit = CreateDummySourceFile("bad_exit.mp4");
        var sourceZeroBytes = CreateDummySourceFile("zero_bytes.mp3");

        var ffmpeg = new FakeFfmpegProcessService
        {
            CustomEncodeBehavior = (inputPath, tempOutputPath) =>
            {
                if (inputPath.EndsWith("bad_exit.mp4", StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(tempOutputPath, [1, 2, 3]);
                    return new FfmpegProcessResult(1, string.Empty, "Invalid data found when processing input");
                }

                // 終了コード 0 だが 0 バイトファイル
                File.WriteAllBytes(tempOutputPath, []);
                return new FfmpegProcessResult(0, string.Empty, string.Empty);
            }
        };

        var deletionService = new FakeFileDeletionService();
        var service = new FlacConversionService(
            ffmpeg,
            new FakeFlacTagService(),
            new FakeReplayGainService(),
            deletionService,
            copyEmbeddedArtworks: static (_, _) => 0);

        var result = await service.ConvertAsync(
            [
                new ConvertibleMediaItem(sourceFailExit, MediaSourceKind.ConvertibleVideo, _tempDir),
                new ConvertibleMediaItem(sourceZeroBytes, MediaSourceKind.ConvertibleAudio, _tempDir)
            ],
            new FlacConversionOptions
            {
                DeleteSourceAfterConversion = true,
                SourceDeletionMode = FlacSourceDeletionMode.PermanentDelete
            });

        Assert.Equal(0, result.ConvertedCount);
        Assert.Equal(2, result.FailedCount);
        Assert.Equal(0, result.DeletedSourceCount);
        Assert.Empty(deletionService.DeletedFiles);
        Assert.True(File.Exists(sourceFailExit));
        Assert.True(File.Exists(sourceZeroBytes));
        Assert.Empty(Directory.EnumerateFiles(_tempDir, "*.tmp.flac"));
    }

    private string CreateDummySourceFile(string fileName)
    {
        var path = Path.Combine(_tempDir, fileName);
        File.WriteAllBytes(path, [0x52, 0x49, 0x46, 0x46, 0x01, 0x02, 0x03, 0x04]);
        return path;
    }

    private sealed class CapturingProgress<T>(List<T> sink) : IProgress<T>
    {
        private readonly object _lock = new();

        public void Report(T value)
        {
            lock (_lock)
            {
                sink.Add(value);
            }
        }
    }

    private sealed class FakeFfmpegProcessService : IFfmpegProcessService
    {
        public Func<string, string, FfmpegProcessResult>? CustomEncodeBehavior { get; set; }

        public FfmpegPathResolution ResolveFfmpegPath(string? configuredPath) =>
            new(true, @"C:\ffmpeg\ffmpeg.exe", true, null);

        public Task<FfmpegValidationResult> ValidateFfmpegAsync(string? configuredPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FfmpegValidationResult(true, @"C:\ffmpeg\ffmpeg.exe", "ffmpeg version 7.1", null, true));

        public Task<FfmpegAudioProbeInfo?> ProbeAudioStreamAsync(
            string ffmpegPath,
            string inputFilePath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<FfmpegAudioProbeInfo?>(
                new FfmpegAudioProbeInfo("pcm_s24le", "s32", 48_000, 24, IsLosslessSource: true));

        public Task<FfmpegProcessResult> RunAsync(
            string ffmpegPath,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken = default,
            int? timeoutMilliseconds = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var inputIndex = -1;
            for (var i = 0; i < arguments.Count - 1; i++)
            {
                if (arguments[i] == "-i")
                {
                    inputIndex = i + 1;
                    break;
                }
            }

            var inputPath = inputIndex >= 0 ? arguments[inputIndex] : string.Empty;
            var outputPath = arguments[^1];

            if (CustomEncodeBehavior is not null)
            {
                return Task.FromResult(CustomEncodeBehavior(inputPath, outputPath));
            }

            File.WriteAllBytes(outputPath, [0x66, 0x4C, 0x61, 0x43, 0x00, 0x01, 0x02, 0x03]);
            return Task.FromResult(new FfmpegProcessResult(0, string.Empty, string.Empty));
        }
    }

    private sealed class FakeFlacTagService : IFlacTagService
    {
        public List<FlacTrack> SavedTracks { get; } = [];

        public Task<FlacTrack> LoadTrackAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FlacTrack
            {
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                Album = "Converted Album",
                AlbumArtist = "Artist",
                SampleRate = 48_000,
                BitsPerSample = 24,
                Channels = 2
            });

        public Task<TrackLoadResult> LoadTracksFromFilesAsync(IEnumerable<string> filePaths, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TrackLoadResult> LoadTracksFromFolderAsync(string folderPath, bool includeSubdirectories = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<FlacTrack> SaveTrackAsync(FlacTrack track, CancellationToken cancellationToken = default)
        {
            lock (SavedTracks)
            {
                SavedTracks.Add(track);
            }

            return Task.FromResult(track);
        }

        public Task<TrackSaveResult> SaveTracksAsync(IEnumerable<FlacTrack> tracks, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeReplayGainService : IReplayGainService
    {
        public Func<string, bool>? FailFileNamePredicate { get; set; }

        public Task<FfmpegValidationResult> ValidateFfmpegAsync(string? configuredPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new FfmpegValidationResult(true, @"C:\ffmpeg\ffmpeg.exe", "ffmpeg 7.1", null, true));

        public Task<ReplayGainBatchResult> CalculateAsync(
            IReadOnlyList<ReplayGainTrackInput> tracks,
            ReplayGainOptions options,
            IProgress<ReplayGainProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var results = new List<ReplayGainTrackResult>(tracks.Count);
            var okCount = 0;
            var failCount = 0;
            var totalRgSteps = tracks.Count;

            for (var i = 0; i < tracks.Count; i++)
            {
                var t = tracks[i];
                progress?.Report(new ReplayGainProgress(
                    ReplayGainProgressPhase.AnalyzingTracks,
                    i,
                    totalRgSteps,
                    t.FileName,
                    $"トラック解析中 ({i + 1}/{tracks.Count}): {t.FileName}"));

                if (FailFileNamePredicate?.Invoke(t.FileName) == true)
                {
                    failCount++;
                    results.Add(new ReplayGainTrackResult(
                        t.FilePath, t.FileName, "Album", Succeeded: false,
                        null, null, null, null, "Simulated ReplayGain error"));
                }
                else
                {
                    okCount++;
                    results.Add(new ReplayGainTrackResult(
                        t.FilePath, t.FileName, "Album", Succeeded: true,
                        TrackGainDb: -6.50, TrackPeak: 0.912345,
                        AlbumGainDb: -7.10, AlbumPeak: 0.950000));
                }

                progress?.Report(new ReplayGainProgress(
                    ReplayGainProgressPhase.AnalyzingTracks,
                    i + 1,
                    totalRgSteps,
                    t.FileName,
                    $"トラック解析中 ({i + 1}/{tracks.Count}): {t.FileName}"));
            }

            progress?.Report(new ReplayGainProgress(
                ReplayGainProgressPhase.Completed,
                totalRgSteps,
                totalRgSteps,
                string.Empty,
                "計算完了"));

            return Task.FromResult(new ReplayGainBatchResult(results, @"C:\ffmpeg\ffmpeg.exe", 1, okCount, failCount, TotalSteps: totalRgSteps));
        }
    }

    private sealed class FakeFileDeletionService : IFileDeletionService
    {
        public List<(string FilePath, FlacSourceDeletionMode Mode)> DeletedFiles { get; } = [];

        public Task<FileDeletionResult> DeleteFileAsync(
            string filePath,
            FlacSourceDeletionMode mode,
            CancellationToken cancellationToken = default)
        {
            DeletedFiles.Add((filePath, mode));
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }

            return Task.FromResult(new FileDeletionResult(true));
        }
    }
}
