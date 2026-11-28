using System;
using System.Collections.Generic;
using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class FilenameFormatEvaluatorTests
{
    [Fact]
    public void FormatFileName_CombinesStandardCustomAndLiteralSegmentsWithZeroPaddingAndExtension()
    {
        var segments = new[]
        {
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
            FilenameFormatSegment.ForLiteral(" - "),
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
            FilenameFormatSegment.ForLiteral("_"),
            FilenameFormatSegment.ForCustomTag("LYRICIST"),
            FilenameFormatSegment.ForLiteral("_"),
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.FileName)
        };

        var track = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\sample.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "OriginalMusic.flac",
            Artist = "SampleArtist",
            TrackNumber = 3,
            CustomTags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["lyricist"] = "SampleWriter"
            }
        };

        var formatted = FilenameFormatEvaluator.FormatFileName(
            segments,
            track,
            InvalidFileNameCharMode.ReplaceWithUnderscore);

        Assert.Equal("03 - SampleArtist_SampleWriter_OriginalMusic.flac", formatted);
    }

    [Theory]
    [InlineData(InvalidFileNameCharMode.ReplaceWithUnderscore, "AC_DC _ What_ _Live_.flac")]
    [InlineData(InvalidFileNameCharMode.ConvertToFullWidth, "AC／DC ： What？ ＂Live＂.flac")]
    [InlineData(InvalidFileNameCharMode.Remove, "ACDC  What Live.flac")]
    [InlineData(InvalidFileNameCharMode.None, "AC/DC : What? \"Live\".flac")]
    public void FormatFileName_AppliesInvalidCharModeProperly(
        InvalidFileNameCharMode mode,
        string expectedFileName)
    {
        var segments = new[]
        {
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
            FilenameFormatSegment.ForLiteral(" : "),
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
        };

        var track = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\01.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "01.flac",
            Artist = "AC/DC",
            Title = "What? \"Live\""
        };

        var actual = FilenameFormatEvaluator.FormatFileName(segments, track, mode);
        Assert.Equal(expectedFileName, actual);
    }

    [Fact]
    public void FormatFileName_WhenTagValuesAreEmpty_ConcatenatesSimplyWithoutDroppingLiterals()
    {
        var segments = new[]
        {
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 2),
            FilenameFormatSegment.ForLiteral(" - "),
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Artist),
            FilenameFormatSegment.ForLiteral(" - "),
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
        };

        var track = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\01.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "01.flac",
            TrackNumber = 1,
            Artist = string.Empty,
            Title = "Untitled"
        };

        var actual = FilenameFormatEvaluator.FormatFileName(
            segments,
            track,
            InvalidFileNameCharMode.ReplaceWithUnderscore);

        Assert.Equal("01 -  - Untitled.flac", actual);
    }

    [Fact]
    public void BuildPreviews_DetectsUnchangedValidationWarningsDuplicatesAndDiskConflicts()
    {
        var segments = new[]
        {
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.Title)
        };

        var unchangedTrack = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\Same.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "Same.flac",
            Title = "Same"
        };
        var emptyResultTrack = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\Empty.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "Empty.flac",
            Title = "   "
        };
        var dupTrack1 = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\Track1.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "Track1.flac",
            Title = "DuplicateName"
        };
        var dupTrack2 = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\Track2.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "Track2.flac",
            Title = "DuplicateName"
        };
        var diskConflictTrack = new FilenameFormatTrackInput
        {
            OriginalFilePath = @"C:\Music\Track3.flac",
            DirectoryPath = @"C:\Music",
            CurrentFileName = "Track3.flac",
            Title = "AlreadyOnDisk"
        };

        var allTracks = new[] { unchangedTrack, emptyResultTrack, dupTrack1, dupTrack2, diskConflictTrack };
        var previews = FilenameFormatEvaluator.BuildPreviews(
            segments,
            InvalidFileNameCharMode.ReplaceWithUnderscore,
            targetTracks: allTracks,
            allTracks: allTracks,
            fileExists: path => string.Equals(path, @"C:\Music\AlreadyOnDisk.flac", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(5, previews.Count);

        Assert.False(previews[0].IsChanged);
        Assert.False(previews[0].CanApply);
        Assert.Equal("変更なし", previews[0].StatusDisplay);

        Assert.True(previews[1].IsChanged);
        Assert.True(previews[1].HasWarning);
        Assert.False(previews[1].CanApply);

        Assert.True(previews[2].HasWarning);
        Assert.Equal(FlacFileNameValidator.DuplicateFileNameWarning, previews[2].WarningMessage);

        Assert.True(previews[3].HasWarning);
        Assert.Equal(FlacFileNameValidator.DuplicateFileNameWarning, previews[3].WarningMessage);

        Assert.True(previews[4].HasWarning);
        Assert.Equal(FlacFileNameValidator.ExistingFileConflictWarning, previews[4].WarningMessage);
    }

    [Fact]
    public void FormatPatternSummary_UsesCustomTagLabelWhenAvailable()
    {
        var segments = new[]
        {
            FilenameFormatSegment.ForStandardTag(FilenameStandardTagKind.TrackNumber, 3),
            FilenameFormatSegment.ForLiteral(" - "),
            FilenameFormatSegment.ForCustomTag("CATALOGNUMBER")
        };

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CATALOGNUMBER"] = "規格品番"
        };

        var summary = FilenameFormatEvaluator.FormatPatternSummary(segments, labels);
        Assert.Equal("[TrackNo.:3桁] - [規格品番].flac", summary);
    }

    [Fact]
    public void InvalidFileNameCharMode_DefaultsToConvertToFullWidth_AndParsesAllModesExplicitly()
    {
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.DefaultMode);
        Assert.Equal(InvalidFileNameCharModeExtensions.ConvertToFullWidthSettingKey, InvalidFileNameCharModeExtensions.DefaultSettingKey);
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.GetDefaultOption().Mode);
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.AllOptions[0].Mode);

        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.ParseOrDefault(null));
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.ParseOrDefault(""));
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.ParseOrDefault("UnknownValue"));
        Assert.Equal(InvalidFileNameCharMode.ReplaceWithUnderscore, InvalidFileNameCharModeExtensions.ParseOrDefault("ReplaceWithUnderscore"));
        Assert.Equal(InvalidFileNameCharMode.ReplaceWithUnderscore, InvalidFileNameCharModeExtensions.ParseOrDefault("replacewithunderscore"));
        Assert.Equal(InvalidFileNameCharMode.ConvertToFullWidth, InvalidFileNameCharModeExtensions.ParseOrDefault("ConvertToFullWidth"));
        Assert.Equal(InvalidFileNameCharMode.Remove, InvalidFileNameCharModeExtensions.ParseOrDefault("Remove"));
        Assert.Equal(InvalidFileNameCharMode.None, InvalidFileNameCharModeExtensions.ParseOrDefault("None"));
    }
}
