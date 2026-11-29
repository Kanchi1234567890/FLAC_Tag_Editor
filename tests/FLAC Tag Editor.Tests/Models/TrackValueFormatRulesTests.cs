using System;
using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class TrackValueFormatRulesTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(1024L, "1.0 KB")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(1048576L, "1.00 MB")]
    [InlineData(38420112L, "36.64 MB")]
    public void FormatByteSize_ReturnsExpectedDisplay(long bytes, string expected)
    {
        Assert.Equal(expected, TrackValueFormatRules.FormatByteSize(bytes));
    }

    [Fact]
    public void FormatTrackDuration_FormatsUnderAndOverOneHour()
    {
        Assert.Equal("04:05", TrackValueFormatRules.FormatTrackDuration(TimeSpan.FromSeconds(245)));
        Assert.Equal("01:02:03", TrackValueFormatRules.FormatTrackDuration(new TimeSpan(1, 2, 3)));
    }

    [Fact]
    public void FormatAudioSpec_FormatsPresentComponentsOnly()
    {
        Assert.Equal(
            "96 kHz / 24-bit / 2ch / 2890 kbps",
            TrackValueFormatRules.FormatAudioSpec(96000, 24, 2, 2890));
        Assert.Equal(
            "44.1 kHz / 16-bit",
            TrackValueFormatRules.FormatAudioSpec(44100, 16, 0, 0));
        Assert.Equal(
            string.Empty,
            TrackValueFormatRules.FormatAudioSpec(0, 0, 0, 0));
    }

    [Theory]
    [InlineData(0u, "")]
    [InlineData(1u, "1")]
    [InlineData(2026u, "2026")]
    public void FormatUIntOrEmpty_ReturnsExpectedText(uint value, string expected)
    {
        Assert.Equal(expected, TrackValueFormatRules.FormatUIntOrEmpty(value));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Line1\r\nLine2\nLine3\rLine4", "Line1 Line2 Line3 Line4")]
    public void NormalizeSingleLineText_ReplacesLineBreaksWithSingleSpace(string? input, string expected)
    {
        Assert.Equal(expected, TrackValueFormatRules.NormalizeSingleLineText(input));
    }

    [Theory]
    [InlineData(null, "", 0u)]
    [InlineData("   ", "", 0u)]
    [InlineData("abc", "", 0u)]
    [InlineData("20a26", "2026", 2026u)]
    [InlineData("99999999999999999999", "4294967295", uint.MaxValue)]
    public void SanitizeNumericText_ExtractsAsciiDigitsAndClampsOverflow(
        string? input,
        string expectedText,
        uint expectedValue)
    {
        var sanitized = TrackValueFormatRules.SanitizeNumericText(input, out var parsed);

        Assert.Equal(expectedText, sanitized);
        Assert.Equal(expectedValue, parsed);
        Assert.Equal(expectedValue, TrackValueFormatRules.ParseUIntOrZero(input));
    }

    [Theory]
    [InlineData(null, true, 0u, 0u)]
    [InlineData("  ", true, 0u, 0u)]
    [InlineData("3", true, 3u, 0u)]
    [InlineData("03/12", true, 3u, 12u)]
    [InlineData("-/10", true, 0u, 10u)]
    [InlineData("5/-", true, 5u, 0u)]
    [InlineData("1/2/3", false, 0u, 0u)]
    [InlineData("1/abc", false, 0u, 0u)]
    public void TryParseCounter_ParsesExpectedValues(
        string? raw,
        bool expectedSuccess,
        uint expectedNumber,
        uint expectedTotal)
    {
        var succeeded = TrackValueFormatRules.TryParseCounter(raw, out var number, out var total);

        Assert.Equal(expectedSuccess, succeeded);
        if (expectedSuccess)
        {
            Assert.Equal(expectedNumber, number);
            Assert.Equal(expectedTotal, total);
        }
    }

    [Theory]
    [InlineData(0u, 0u, true, "")]
    [InlineData(3u, 12u, true, "03/12")]
    [InlineData(3u, 0u, true, "03")]
    [InlineData(0u, 12u, true, "-/12")]
    [InlineData(1u, 2u, false, "1/2")]
    [InlineData(0u, 2u, false, "-/2")]
    public void FormatCounter_ReturnsExpectedDisplay(
        uint number,
        uint total,
        bool padTwoDigits,
        string expected)
    {
        Assert.Equal(expected, TrackValueFormatRules.FormatCounter(number, total, padTwoDigits));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   ", 1)]
    [InlineData(" ;  ; ", 0)]
    [InlineData("Single", 1)]
    [InlineData("A; B; C", 3)]
    public void CountCustomValues_ReturnsExpectedCount(string? rawValue, int expected)
    {
        Assert.Equal(expected, MultiValueTagRules.CountCustomValues(rawValue));
    }

    [Fact]
    public void ResolveDefaultNextType_FollowsPriorityOrder()
    {
        Assert.Equal(
            ArtworkPictureType.FrontCover,
            ArtworkPictureTypeCatalog.ResolveDefaultNextType([]));
        Assert.Equal(
            ArtworkPictureType.BackCover,
            ArtworkPictureTypeCatalog.ResolveDefaultNextType([ArtworkPictureType.FrontCover]));
        Assert.Equal(
            ArtworkPictureType.LeafletPage,
            ArtworkPictureTypeCatalog.ResolveDefaultNextType([ArtworkPictureType.FrontCover, ArtworkPictureType.BackCover]));
        Assert.Equal(
            ArtworkPictureType.Other,
            ArtworkPictureTypeCatalog.ResolveDefaultNextType(
            [
                ArtworkPictureType.FrontCover,
                ArtworkPictureType.BackCover,
                ArtworkPictureType.LeafletPage
            ]));
    }

    [Fact]
    public void CustomTagDefinitionSequenceEqual_DetectsAllFieldDifferences()
    {
        var baseline = new[]
        {
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true, IsSearchable: true),
            new CustomTagDefinition("CATALOGNUMBER", "", IsVisible: false, IsSearchable: false)
        };

        Assert.True(CustomTagDefinitionRules.SequenceEqual(baseline,
        [
            new CustomTagDefinition("LABEL", "レーベル", IsVisible: true, IsSearchable: true),
            new CustomTagDefinition("CATALOGNUMBER", "", IsVisible: false, IsSearchable: false)
        ]));

        Assert.False(CustomTagDefinitionRules.SequenceEqual(baseline, [baseline[0]]));
        Assert.False(CustomTagDefinitionRules.SequenceEqual(baseline,
        [
            new CustomTagDefinition("LABEL", "別ラベル", IsVisible: true, IsSearchable: true),
            baseline[1]
        ]));
        Assert.False(CustomTagDefinitionRules.SequenceEqual(baseline,
        [
            baseline[0],
            new CustomTagDefinition("CATALOGNUMBER", "", IsVisible: false, IsSearchable: true)
        ]));
    }

    [Fact]
    public void SearchReplaceCatalogAndQueryHelpers_BehaveConsistently()
    {
        Assert.Equal("独自タグ", SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName(null));
        Assert.Equal("独自タグ: LABEL", SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName("LABEL", ""));
        Assert.Equal("独自タグ: LABEL", SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName("LABEL", "LABEL"));
        Assert.Equal("独自タグ: レーベル (LABEL)", SearchReplaceTargetCatalog.FormatCustomTagFieldDisplayName("LABEL", "レーベル"));

        var allQuery = new SearchReplaceQuery { SearchPattern = "test", Target = SearchReplaceTarget.All };
        Assert.True(allQuery.IncludesTarget(SearchReplaceTarget.Title));
        Assert.True(allQuery.IncludesCustomTags);
        Assert.True(allQuery.ShouldProcessDefinedCustomTag("LABEL", isSearchable: true));
        Assert.False(allQuery.ShouldProcessDefinedCustomTag("LABEL", isSearchable: false));

        var specificQuery = new SearchReplaceQuery
        {
            SearchPattern = "test",
            Target = SearchReplaceTarget.SpecificCustomTag,
            CustomTagKey = "label"
        };
        Assert.False(specificQuery.IncludesTarget(SearchReplaceTarget.Title));
        Assert.True(specificQuery.IncludesCustomTags);
        Assert.True(specificQuery.ShouldProcessDefinedCustomTag("LABEL", isSearchable: false));
        Assert.False(specificQuery.ShouldProcessDefinedCustomTag("LYRICIST", isSearchable: true));
    }
}
