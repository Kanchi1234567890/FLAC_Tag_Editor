using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class MultiValueTagRulesTests
{
    [Fact]
    public void Join_WhenValuesIsNull_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, MultiValueTagRules.Join(null));
    }

    [Fact]
    public void Join_FiltersNullAndWhitespaceValues()
    {
        var result = MultiValueTagRules.Join(["Artist A", null, "", "   ", "Artist B"]);

        Assert.Equal("Artist A; Artist B", result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SplitStandardValues_WhenNullOrWhitespace_ReturnsEmpty(string? input)
    {
        Assert.Empty(MultiValueTagRules.SplitStandardValues(input));
    }

    [Fact]
    public void SplitStandardValues_WithoutSeparator_ReturnsSingleTrimmedValue()
    {
        var result = MultiValueTagRules.SplitStandardValues("  Rock;Pop  ");

        Assert.Equal(["Rock;Pop"], result);
    }

    [Fact]
    public void SplitStandardValues_WithSeparator_SplitsTrimsAndRemovesEmpty()
    {
        var result = MultiValueTagRules.SplitStandardValues(" Artist A ;  ; Artist B ; Artist C ");

        Assert.Equal(["Artist A", "Artist B", "Artist C"], result);
    }

    [Fact]
    public void SplitSeparatedParts_RemovesEmptyAndWhitespaceParts()
    {
        var result = MultiValueTagRules.SplitSeparatedParts("One; ;  ; Two; ");

        Assert.Equal(["One", "Two"], result);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("Single", 1)]
    [InlineData("A; B; C", 3)]
    public void CountStandardValues_ReturnsExpectedCount(string? input, int expected)
    {
        Assert.Equal(expected, MultiValueTagRules.CountStandardValues(input));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]
    [InlineData(2, "複数値 (2 件・「; 」区切りで保存)")]
    [InlineData(4, "複数値 (4 件・「; 」区切りで保存)")]
    public void FormatBadgeText_ReturnsExpectedText(int count, string expected)
    {
        Assert.Equal(expected, MultiValueTagRules.FormatBadgeText(count));
    }
}
