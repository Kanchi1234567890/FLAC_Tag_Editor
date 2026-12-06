using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class MediaFileFormatCatalogTests
{
    [Theory]
    [InlineData(@"C:\Music\01.flac")]
    [InlineData(@"C:\Music\01.FLAC")]
    [InlineData(@"01 - Sample.Flac")]
    public void ClassifyByPath_FlacExtension_ReturnsFlac(string path)
    {
        Assert.Equal(MediaSourceKind.Flac, MediaFileFormatCatalog.ClassifyByPath(path));
        Assert.True(MediaFileFormatCatalog.IsFlacFile(path));
        Assert.False(MediaFileFormatCatalog.IsConvertibleMediaFile(path));
        Assert.True(MediaFileFormatCatalog.IsSupportedMediaFile(path));
    }

    [Theory]
    [InlineData(@"C:\Music\song.mp3")]
    [InlineData(@"C:\Music\song.WAV")]
    [InlineData(@"C:\Music\song.m4a")]
    [InlineData(@"C:\Music\song.aac")]
    [InlineData(@"C:\Music\song.ogg")]
    [InlineData(@"C:\Music\song.oga")]
    [InlineData(@"C:\Music\song.opus")]
    [InlineData(@"C:\Music\song.wma")]
    [InlineData(@"C:\Music\song.aiff")]
    [InlineData(@"C:\Music\song.aif")]
    [InlineData(@"C:\Music\song.ape")]
    [InlineData(@"C:\Music\song.wv")]
    [InlineData(@"C:\Music\song.alac")]
    [InlineData(@"C:\Music\song.dsf")]
    [InlineData(@"C:\Music\song.dff")]
    [InlineData(@"C:\Music\song.mka")]
    [InlineData(@"C:\Music\song.w64")]
    public void ClassifyByPath_ConvertibleAudioExtensions_ReturnsConvertibleAudio(string path)
    {
        Assert.Equal(MediaSourceKind.ConvertibleAudio, MediaFileFormatCatalog.ClassifyByPath(path));
        Assert.False(MediaFileFormatCatalog.IsFlacFile(path));
        Assert.True(MediaFileFormatCatalog.IsConvertibleAudioFile(path));
        Assert.False(MediaFileFormatCatalog.IsConvertibleVideoFile(path));
        Assert.True(MediaFileFormatCatalog.IsConvertibleMediaFile(path));
        Assert.True(MediaFileFormatCatalog.IsSupportedMediaFile(path));
    }

    [Theory]
    [InlineData(@"C:\Video\live.mp4")]
    [InlineData(@"C:\Video\live.MKV")]
    [InlineData(@"C:\Video\live.webm")]
    [InlineData(@"C:\Video\live.mov")]
    [InlineData(@"C:\Video\live.avi")]
    [InlineData(@"C:\Video\live.m4v")]
    [InlineData(@"C:\Video\live.ts")]
    [InlineData(@"C:\Video\live.mts")]
    [InlineData(@"C:\Video\live.m2ts")]
    [InlineData(@"C:\Video\live.flv")]
    [InlineData(@"C:\Video\live.wmv")]
    [InlineData(@"C:\Video\live.mpg")]
    [InlineData(@"C:\Video\live.mpeg")]
    public void ClassifyByPath_ConvertibleVideoExtensions_ReturnsConvertibleVideo(string path)
    {
        Assert.Equal(MediaSourceKind.ConvertibleVideo, MediaFileFormatCatalog.ClassifyByPath(path));
        Assert.False(MediaFileFormatCatalog.IsFlacFile(path));
        Assert.False(MediaFileFormatCatalog.IsConvertibleAudioFile(path));
        Assert.True(MediaFileFormatCatalog.IsConvertibleVideoFile(path));
        Assert.True(MediaFileFormatCatalog.IsConvertibleMediaFile(path));
        Assert.True(MediaFileFormatCatalog.IsSupportedMediaFile(path));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"C:\Music\cover.jpg")]
    [InlineData(@"C:\Music\cover.png")]
    [InlineData(@"C:\Music\album.cue")]
    [InlineData(@"C:\Music\rip.log")]
    [InlineData(@"C:\Music\README")]
    public void ClassifyByPath_UnsupportedOrEmpty_ReturnsUnsupported(string? path)
    {
        Assert.Equal(MediaSourceKind.Unsupported, MediaFileFormatCatalog.ClassifyByPath(path));
        Assert.False(MediaFileFormatCatalog.IsFlacFile(path));
        Assert.False(MediaFileFormatCatalog.IsConvertibleMediaFile(path));
        Assert.False(MediaFileFormatCatalog.IsSupportedMediaFile(path));
    }

    [Fact]
    public void ConvertibleMediaItem_IsVideo_ReflectsMediaSourceKind()
    {
        var audioItem = new ConvertibleMediaItem(@"C:\Music\01.mp3", MediaSourceKind.ConvertibleAudio);
        var videoItem = new ConvertibleMediaItem(@"C:\Video\01.mp4", MediaSourceKind.ConvertibleVideo, @"C:\Video");

        Assert.False(audioItem.IsVideo);
        Assert.Null(audioItem.SourceRootDirectoryPath);
        Assert.True(videoItem.IsVideo);
        Assert.Equal(@"C:\Video", videoItem.SourceRootDirectoryPath);
    }
}
