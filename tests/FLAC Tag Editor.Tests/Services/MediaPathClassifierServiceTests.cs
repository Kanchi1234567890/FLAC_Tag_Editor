using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class MediaPathClassifierServiceTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly MediaPathClassifierService _service = new();

    public MediaPathClassifierServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"FlacTagEditor_DropTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // 一時ディレクトリ削除失敗は無視
        }
    }

    [Fact]
    public async Task ClassifyPathsAsync_MixedFilesAndNestedFolders_ClassifiesFlacAndConvertibleWithSourceRoots()
    {
        var standaloneFlac = CreateDummyFile("standalone.flac");
        var standaloneMp3 = CreateDummyFile("standalone.mp3");
        var standaloneCover = CreateDummyFile("cover.jpg");

        var albumDir = Path.Combine(_tempRoot, "AlbumA");
        var disc1Flac = CreateDummyFile(Path.Combine("AlbumA", "Disc1", "01.flac"));
        var disc2Wav = CreateDummyFile(Path.Combine("AlbumA", "Disc2", "02.wav"));
        var bonusMp4 = CreateDummyFile(Path.Combine("AlbumA", "Bonus", "mv.mp4"));
        CreateDummyFile(Path.Combine("AlbumA", "booklet.pdf"));

        var result = await _service.ClassifyPathsAsync([
            standaloneFlac,
            standaloneMp3,
            standaloneCover,
            albumDir
        ]);

        Assert.True(result.HasFlacFiles);
        Assert.True(result.HasConvertibleMedia);
        Assert.Equal(
            new[] { disc1Flac, standaloneFlac }.OrderBy(p => p, StringComparer.OrdinalIgnoreCase),
            result.FlacFilePaths);
        Assert.Equal(3, result.ConvertibleItems.Count);
        Assert.Equal(result.ConvertibleItems.Select(i => i.FilePath), result.ConvertibleMediaFilePaths);

        var standaloneItem = Assert.Single(result.ConvertibleItems, i => string.Equals(i.FilePath, standaloneMp3, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(MediaSourceKind.ConvertibleAudio, standaloneItem.Kind);
        Assert.Null(standaloneItem.SourceRootDirectoryPath);

        var wavItem = Assert.Single(result.ConvertibleItems, i => string.Equals(i.FilePath, disc2Wav, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(MediaSourceKind.ConvertibleAudio, wavItem.Kind);
        Assert.Equal(albumDir, wavItem.SourceRootDirectoryPath);

        var mp4Item = Assert.Single(result.ConvertibleItems, i => string.Equals(i.FilePath, bonusMp4, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(MediaSourceKind.ConvertibleVideo, mp4Item.Kind);
        Assert.True(mp4Item.IsVideo);
        Assert.Equal(albumDir, mp4Item.SourceRootDirectoryPath);

        Assert.Equal(2, result.UnsupportedFileCount);
        Assert.Equal(0, result.MissingPathCount);
    }

    [Fact]
    public async Task ClassifyPathsAsync_DuplicateFilesAndOverlappingFolder_DeduplicatesAndPreservesOutermostRoot()
    {
        var outerDir = Path.Combine(_tempRoot, "Collection");
        var innerDir = Path.Combine(outerDir, "Album1");
        var nestedOpus = CreateDummyFile(Path.Combine("Collection", "Album1", "01.opus"));
        var nestedFlac = CreateDummyFile(Path.Combine("Collection", "Album1", "02.flac"));

        // 単体ファイル → 内側フォルダ → 外側フォルダ（末尾スラッシュ違い含む）の順で重複指定
        var result = await _service.ClassifyPathsAsync([
            nestedOpus,
            nestedFlac.ToUpperInvariant(),
            innerDir,
            outerDir + Path.DirectorySeparatorChar
        ]);

        Assert.Single(result.FlacFilePaths);
        var item = Assert.Single(result.ConvertibleItems);
        Assert.Equal(nestedOpus, item.FilePath);
        Assert.Equal(outerDir, item.SourceRootDirectoryPath);
    }

    [Fact]
    public async Task ClassifyPathsAsync_WhenIncludeSubdirectoriesFalse_ScansTopLevelOnly()
    {
        var folder = Path.Combine(_tempRoot, "FlatScan");
        var topFlac = CreateDummyFile(Path.Combine("FlatScan", "top.flac"));
        CreateDummyFile(Path.Combine("FlatScan", "Sub", "nested.flac"));

        var result = await _service.ClassifyPathsAsync([folder], includeSubdirectories: false);

        Assert.Equal([topFlac], result.FlacFilePaths);
    }

    [Fact]
    public async Task ClassifyPathsAsync_MissingPathsAndEmptyInput_HandlesGracefully()
    {
        var emptyResult = await _service.ClassifyPathsAsync([]);
        Assert.False(emptyResult.HasAnySupportedMedia);
        Assert.Equal(0, emptyResult.MissingPathCount);

        var missingPath = Path.Combine(_tempRoot, "does_not_exist.flac");
        var missingResult = await _service.ClassifyPathsAsync([missingPath, "   "]);
        Assert.False(missingResult.HasAnySupportedMedia);
        Assert.Equal(1, missingResult.MissingPathCount);
    }

    [Fact]
    public async Task ClassifyPathsAsync_WhenCanceled_ThrowsOperationCanceledException()
    {
        var file = CreateDummyFile("01.flac");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _service.ClassifyPathsAsync([file], cancellationToken: cts.Token));
    }

    private string CreateDummyFile(string relativePath)
    {
        var fullPath = Path.Combine(_tempRoot, relativePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullPath, [0x00]);
        return fullPath;
    }
}
