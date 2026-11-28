using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class CustomTagDefinitionTests
{
    [Theory]
    [InlineData("TITLE", true)]
    [InlineData("artist", true)]
    [InlineData("  AlbumArtist  ", true)]
    [InlineData("METADATA_BLOCK_PICTURE", true)]
    [InlineData("COMPOSER", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void CustomTagEntry_IsReservedKey_DetectsStandardVorbisKeys(string? key, bool expected)
    {
        Assert.Equal(expected, CustomTagEntry.IsReservedKey(key));
    }

    [Fact]
    public void CustomTagEntry_ValidateKey_ReturnsErrorForReservedKeyAndNullForAllowedOrBlank()
    {
        Assert.NotNull(CustomTagEntry.ValidateKey("Genre"));
        Assert.Null(CustomTagEntry.ValidateKey("COMPOSER"));
        Assert.Null(CustomTagEntry.ValidateKey("   "));
        Assert.Null(CustomTagEntry.ValidateKey(null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ValidateDefinitionKey_WhenBlank_ReturnsError(string? key)
    {
        Assert.NotNull(CustomTagDefinitionRules.ValidateDefinitionKey(key));
    }

    [Theory]
    [InlineData("BAD=KEY")]
    [InlineData("BAD~KEY")]
    [InlineData("日本語キー")]
    [InlineData("TAB\tKEY")]
    public void ValidateDefinitionKey_WhenInvalidVorbisFieldChars_ReturnsError(string key)
    {
        Assert.NotNull(CustomTagDefinitionRules.ValidateDefinitionKey(key));
    }

    [Fact]
    public void ValidateDefinitionKey_WhenReservedKey_ReturnsError()
    {
        Assert.NotNull(CustomTagDefinitionRules.ValidateDefinitionKey("album"));
    }

    [Fact]
    public void ValidateDefinitionKey_WhenDuplicateIgnoringCase_ReturnsError()
    {
        var error = CustomTagDefinitionRules.ValidateDefinitionKey("composer", ["LYRICIST", "COMPOSER"]);

        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateDefinitionKey_WhenValidAndUnique_ReturnsNull()
    {
        var error = CustomTagDefinitionRules.ValidateDefinitionKey("  CATALOGNUMBER  ", ["COMPOSER"]);

        Assert.Null(error);
    }

    [Fact]
    public void DisplayLabel_FallsBackToKeyWhenLabelIsBlank()
    {
        var withLabel = new CustomTagDefinition("COMPOSER", "作曲", true);
        var withoutLabel = new CustomTagDefinition("COMPOSER", "   ", true);

        Assert.Equal("作曲", withLabel.DisplayLabel);
        Assert.Equal("COMPOSER", withoutLabel.DisplayLabel);
    }

    [Fact]
    public void Normalize_FiltersInvalidReservedAndDuplicateEntriesAndCountsSkipped()
    {
        var settings = new CustomTagDefinitionSettings
        {
            Definitions =
            [
                new CustomTagDefinitionEntry { Key = "  COMPOSER ", Label = " 作曲 ", IsVisible = true },
                new CustomTagDefinitionEntry { Key = "composer", Label = "重複", IsVisible = true },
                new CustomTagDefinitionEntry { Key = "TITLE", Label = "予約キー", IsVisible = true },
                new CustomTagDefinitionEntry { Key = "BAD=KEY", Label = "不正文字", IsVisible = true },
                null!,
                new CustomTagDefinitionEntry { Key = "LABEL", Label = "   ", IsVisible = false }
            ]
        };

        var normalized = CustomTagDefinitionRules.Normalize(settings, out var skipped);

        Assert.Equal(4, skipped);
        Assert.Equal(2, normalized.Count);
        Assert.Equal(new CustomTagDefinition("COMPOSER", "作曲", true), normalized[0]);
        Assert.Equal(new CustomTagDefinition("LABEL", string.Empty, false), normalized[1]);
    }

    [Fact]
    public void ToSettings_RoundTripsDefinitions()
    {
        var definitions = new[]
        {
            new CustomTagDefinition("COMPOSER", "作曲", true, true),
            new CustomTagDefinition("MOOD", string.Empty, false, false)
        };

        var settings = CustomTagDefinitionRules.ToSettings(definitions);
        var roundTripped = CustomTagDefinitionRules.Normalize(settings, out var skipped);

        Assert.Equal(0, skipped);
        Assert.Equal(definitions, roundTripped);
    }

    [Fact]
    public void CustomTagDefinition_DefaultsIsSearchableToTrue()
    {
        var definition = new CustomTagDefinition("COMPOSER", "作曲", IsVisible: true);
        var entry = new CustomTagDefinitionEntry { Key = "COMPOSER", Label = "作曲", IsVisible = true };

        Assert.True(definition.IsSearchable);
        Assert.True(entry.IsSearchable);
    }
}
