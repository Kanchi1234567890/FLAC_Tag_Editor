using System.Collections.Generic;
using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class ReplayGainServiceTests
{
    private static ReplayGainTrackInput CreateTrack(
        string filePath,
        string directoryPath,
        string album = "",
        string albumArtist = "",
        int sampleRate = 44100,
        int bitsPerSample = 16,
        int channels = 2)
    {
        return new ReplayGainTrackInput(
            FilePath: filePath,
            FileName: System.IO.Path.GetFileName(filePath),
            DirectoryPath: directoryPath,
            Album: album,
            AlbumArtist: albumArtist,
            SampleRate: sampleRate,
            BitsPerSample: bitsPerSample,
            Channels: channels);
    }

    [Fact]
    public void TryParseReplayGainOutput_ParsesStandardFfmpegStderr()
    {
        var stderr = """
            [Parsed_replaygain_0 @ 000001] track_gain = -7.23 dB
            [Parsed_replaygain_0 @ 000001] track_peak = 0.988553
            """;

        var parsed = ReplayGainService.TryParseReplayGainOutput(stderr, string.Empty, out var gainDb, out var peak);

        Assert.True(parsed);
        Assert.Equal(-7.23, gainDb, precision: 6);
        Assert.Equal(0.988553, peak, precision: 6);
    }

    [Fact]
    public void TryParseReplayGainOutput_FallsBackToStdoutAndUsesLastMatch()
    {
        var stdout = """
            track_gain = +1.00 dB
            track_peak = 0.500000
            track_gain = +2.35 dB
            track_peak = 0.812345
            """;

        var parsed = ReplayGainService.TryParseReplayGainOutput(string.Empty, stdout, out var gainDb, out var peak);

        Assert.True(parsed);
        Assert.Equal(2.35, gainDb, precision: 6);
        Assert.Equal(0.812345, peak, precision: 6);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("track_gain = -5.00 dB", "")]
    [InlineData("track_peak = 0.900000", "")]
    [InlineData("track_gain = invalid dB\ntrack_peak = 0.9", "")]
    public void TryParseReplayGainOutput_WhenMissingOrInvalid_ReturnsFalse(string stderr, string stdout)
    {
        var parsed = ReplayGainService.TryParseReplayGainOutput(stderr, stdout, out _, out _);

        Assert.False(parsed);
    }

    [Fact]
    public void BuildAlbumGroups_ByAlbumTag_GroupsByAlbumArtistAndAlbumAndFallsBackToFolderWhenAlbumBlank()
    {
        var tracks = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\A\01.flac", @"C:\Music\A", album: "Album One", albumArtist: "Artist X"),
            CreateTrack(@"C:\Music\A\02.flac", @"C:\Music\A", album: "album one", albumArtist: "artist x"),
            CreateTrack(@"C:\Music\B\01.flac", @"C:\Music\B", album: "Album One", albumArtist: "Artist Y"),
            CreateTrack(@"C:\Music\Misc\01.flac", @"C:\Music\Misc", album: "   ", albumArtist: "Artist Z"),
            CreateTrack(@"C:\Music\Misc\02.flac", @"C:\Music\Misc\", album: "", albumArtist: "")
        };

        var groups = ReplayGainService.BuildAlbumGroups(tracks, ReplayGainAlbumGroupingMode.ByAlbumTag);

        Assert.Equal(3, groups.Count);
        Assert.Equal([0, 1], groups[0].TrackIndices);
        Assert.Equal("Artist X - Album One", groups[0].DisplayLabel);
        Assert.Equal([2], groups[1].TrackIndices);
        Assert.Equal("Artist Y - Album One", groups[1].DisplayLabel);
        Assert.Equal([3, 4], groups[2].TrackIndices);
        Assert.Equal("Misc (フォルダ)", groups[2].DisplayLabel);
    }

    [Fact]
    public void BuildAlbumGroups_ByFolder_NormalizesTrailingSeparatorsAndCase()
    {
        var tracks = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\Disc1\01.flac", @"C:\Music\Disc1\"),
            CreateTrack(@"C:\Music\disc1\02.flac", @"C:\Music\disc1"),
            CreateTrack(@"C:\Music\Disc2\01.flac", @"C:\Music\Disc2")
        };

        var groups = ReplayGainService.BuildAlbumGroups(tracks, ReplayGainAlbumGroupingMode.ByFolder);

        Assert.Equal(2, groups.Count);
        Assert.Equal([0, 1], groups[0].TrackIndices);
        Assert.Equal("Disc1", groups[0].DisplayLabel);
        Assert.Equal([2], groups[1].TrackIndices);
        Assert.Equal("Disc2", groups[1].DisplayLabel);
    }

    [Fact]
    public void BuildAlbumGroups_SingleAlbum_CombinesAllTracksIntoOneGroup()
    {
        var tracks = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\A\01.flac", @"C:\Music\A", album: "A"),
            CreateTrack(@"C:\Music\B\02.flac", @"C:\Music\B", album: "B")
        };

        var groups = ReplayGainService.BuildAlbumGroups(tracks, ReplayGainAlbumGroupingMode.SingleAlbum);

        Assert.Single(groups);
        Assert.Equal([0, 1], groups[0].TrackIndices);
        Assert.Equal("単一アルバム", groups[0].DisplayLabel);
    }

    [Fact]
    public void HasUniformAudioFormat_ReturnsTrueOnlyWhenAllValidAndIdentical()
    {
        var uniform = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\01.flac", @"C:\Music", sampleRate: 44100, bitsPerSample: 16, channels: 2),
            CreateTrack(@"C:\Music\02.flac", @"C:\Music", sampleRate: 44100, bitsPerSample: 16, channels: 2)
        };
        var mixedSampleRate = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\01.flac", @"C:\Music", sampleRate: 44100, bitsPerSample: 16, channels: 2),
            CreateTrack(@"C:\Music\02.flac", @"C:\Music", sampleRate: 96000, bitsPerSample: 16, channels: 2)
        };
        var invalidMetadata = new List<ReplayGainTrackInput>
        {
            CreateTrack(@"C:\Music\01.flac", @"C:\Music", sampleRate: 0, bitsPerSample: 16, channels: 2)
        };

        Assert.True(ReplayGainService.HasUniformAudioFormat(uniform));
        Assert.False(ReplayGainService.HasUniformAudioFormat(mixedSampleRate));
        Assert.False(ReplayGainService.HasUniformAudioFormat(invalidMetadata));
        Assert.False(ReplayGainService.HasUniformAudioFormat([]));
    }

    [Fact]
    public void EscapeForFfconcat_ConvertsBackslashesAndEscapesSingleQuotes()
    {
        var escaped = ReplayGainService.EscapeForFfconcat(@"C:\Music\It's A Test\01.flac");

        Assert.Equal(@"C:/Music/It'\''s A Test/01.flac", escaped);
    }

    [Fact]
    public void ExtractErrorDetail_SkipsReplayGainPrefixLinesAndFallsBackWithExitCode()
    {
        var stderr = """
            Input #0, flac, from 'broken.flac':
            Invalid data found when processing input
            [Parsed_replaygain_0 @ 000001] track_gain = -1.00 dB
            """;

        Assert.Equal("Invalid data found when processing input", ReplayGainService.ExtractErrorDetail(stderr, 1));
        Assert.Contains("42", ReplayGainService.ExtractErrorDetail(string.Empty, 42));
    }
}
