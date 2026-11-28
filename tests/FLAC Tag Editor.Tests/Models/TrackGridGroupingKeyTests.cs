using System;
using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class TrackGridGroupingKeyTests
{
    [Fact]
    public void ForStandard_WhenCustomTagKind_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TrackGridGroupingKey.ForStandard(TrackGridGroupingKind.CustomTag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ForCustomTag_WhenBlankKey_FallsBackToNone(string? key)
    {
        var groupingKey = TrackGridGroupingKey.ForCustomTag(key!);

        Assert.True(groupingKey.IsNone);
        Assert.False(groupingKey.IsGrouped);
        Assert.False(groupingKey.IsCustomTag);
    }

    [Fact]
    public void ToSettingKey_And_TryParseSettingKey_RoundTripAllStandardDefinitions()
    {
        Assert.Equal(7, TrackGridGroupingExtensions.StandardDefinitions.Count);

        foreach (var definition in TrackGridGroupingExtensions.StandardDefinitions)
        {
            var key = definition.GroupingKey;
            var settingKey = key.ToSettingKey();

            Assert.True(TrackGridGroupingKey.TryParseSettingKey(settingKey, out var parsed));
            Assert.Equal(key, parsed);
            Assert.True(TrackGridGroupingKey.TryParseSettingKey(settingKey.ToLowerInvariant(), out var parsedLower));
            Assert.Equal(key, parsedLower);
        }
    }

    [Fact]
    public void ToSettingKey_And_TryParseSettingKey_RoundTripCustomTagKey()
    {
        var key = TrackGridGroupingKey.ForCustomTag("  LABEL  ");

        Assert.True(key.IsGrouped);
        Assert.True(key.IsCustomTag);
        Assert.Equal("Custom:LABEL", key.ToSettingKey());
        Assert.True(TrackGridGroupingKey.TryParseSettingKey("custom:LABEL", out var parsed));
        Assert.Equal(key, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Custom:")]
    [InlineData("Custom:   ")]
    [InlineData("InvalidGroup")]
    public void TryParseSettingKey_WhenInvalid_ReturnsFalseAndNone(string? settingKey)
    {
        Assert.False(TrackGridGroupingKey.TryParseSettingKey(settingKey, out var parsed));
        Assert.Equal(TrackGridGroupingKey.None, parsed);
    }

    [Fact]
    public void Equality_IsCaseInsensitiveForCustomTagKey()
    {
        var left = TrackGridGroupingKey.ForCustomTag("COMPOSER");
        var right = TrackGridGroupingKey.ForCustomTag("composer");

        Assert.Equal(left, right);
        Assert.True(left == right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
    }

    [Fact]
    public void CreateCustomTagGroupingDefinition_And_Labels_ReturnExpectedText()
    {
        var def = TrackGridGroupingExtensions.CreateCustomTagGroupingDefinition(
            new CustomTagDefinition("LABEL", "レーベル", true));

        Assert.Equal("Custom:LABEL", def.Key);
        Assert.Equal("レーベル (LABEL)", def.DisplayName);
        Assert.Equal("(レーベル未設定)", def.EmptyGroupLabel);

        var customKey = TrackGridGroupingKey.ForCustomTag("LABEL");
        Assert.Equal("(LABEL未設定)", TrackGridGroupingExtensions.GetEmptyGroupLabel(customKey));
        Assert.Equal("LABEL", TrackGridGroupingExtensions.GetDisplayName(customKey));
        Assert.Equal("(アルバム未設定)", TrackGridGroupingExtensions.GetEmptyGroupLabel(TrackGridGroupingKey.ForStandard(TrackGridGroupingKind.Album)));
    }
}
