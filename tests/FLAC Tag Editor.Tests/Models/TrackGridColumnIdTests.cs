using System;
using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class TrackGridColumnIdTests
{
    [Fact]
    public void ForStandard_WhenCustomTagKind_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => TrackGridColumnId.ForStandard(TrackGridColumnKind.CustomTag));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ForCustomTag_WhenBlankKey_FallsBackToNone(string? key)
    {
        var id = TrackGridColumnId.ForCustomTag(key!);

        Assert.True(id.IsNone);
        Assert.False(id.IsCustomTag);
        Assert.False(id.IsEditable);
    }

    [Fact]
    public void ToSettingKey_And_TryParseSettingKey_RoundTripStandardColumns()
    {
        foreach (var definition in TrackGridColumnKindExtensions.AllDefinitions)
        {
            var id = definition.ColumnId;
            var settingKey = id.ToSettingKey();

            Assert.True(TrackGridColumnId.TryParseSettingKey(settingKey, out var parsed));
            Assert.Equal(id, parsed);
            Assert.True(TrackGridColumnId.TryParseSettingKey(settingKey.ToLowerInvariant(), out var parsedLower));
            Assert.Equal(id, parsedLower);
        }
    }

    [Fact]
    public void ToSettingKey_And_TryParseSettingKey_RoundTripCustomTagColumn()
    {
        var id = TrackGridColumnId.ForCustomTag("  COMPOSER  ");

        Assert.Equal("Custom:COMPOSER", id.ToSettingKey());
        Assert.True(TrackGridColumnId.TryParseSettingKey("custom:COMPOSER", out var parsed));
        Assert.Equal(id, parsed);
        Assert.True(parsed.IsCustomTag);
        Assert.True(parsed.IsEditable);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Custom:")]
    [InlineData("Custom:   ")]
    [InlineData("UnknownColumn")]
    public void TryParseSettingKey_WhenInvalid_ReturnsFalseAndNone(string? settingKey)
    {
        Assert.False(TrackGridColumnId.TryParseSettingKey(settingKey, out var parsed));
        Assert.Equal(TrackGridColumnId.None, parsed);
    }

    [Fact]
    public void Equality_IsCaseInsensitiveForCustomTagKeys()
    {
        var left = TrackGridColumnId.ForCustomTag("COMPOSER");
        var right = TrackGridColumnId.ForCustomTag("composer");

        Assert.Equal(left, right);
        Assert.True(left == right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
    }

    [Fact]
    public void ClampWidth_HandlesNonResizableInvalidAndBounds()
    {
        Assert.True(TrackGridColumnKindExtensions.TryGetDefinition(TrackGridColumnKind.Artwork, out var fixedDef));
        Assert.Equal(fixedDef.DefaultWidth, fixedDef.ClampWidth(300));

        Assert.True(TrackGridColumnKindExtensions.TryGetDefinition(TrackGridColumnKind.Title, out var resizableDef));
        Assert.Equal(resizableDef.DefaultWidth, resizableDef.ClampWidth(double.NaN));
        Assert.Equal(resizableDef.DefaultWidth, resizableDef.ClampWidth(0));
        Assert.Equal(resizableDef.MinWidth, resizableDef.ClampWidth(10));
        Assert.Equal(TrackGridColumnKindExtensions.MaxColumnWidth, resizableDef.ClampWidth(5000));
        Assert.Equal(246, resizableDef.ClampWidth(245.6));
    }

    [Fact]
    public void CreateCustomTagColumnDefinition_FormatsDisplayNameAndHeaderText()
    {
        var withLabel = TrackGridColumnKindExtensions.CreateCustomTagColumnDefinition(
            new CustomTagDefinition("COMPOSER", "作曲", true),
            defaultDisplayIndex: 13);
        var withoutLabel = TrackGridColumnKindExtensions.CreateCustomTagColumnDefinition(
            new CustomTagDefinition("MOOD", string.Empty, true),
            defaultDisplayIndex: 14);

        Assert.Equal("Custom:COMPOSER", withLabel.Key);
        Assert.Equal("作曲 (COMPOSER)", withLabel.DisplayName);
        Assert.Equal("作曲", withLabel.EffectiveHeaderText);
        Assert.Equal("MOOD", withoutLabel.DisplayName);
        Assert.Equal("MOOD", withoutLabel.EffectiveHeaderText);
    }
}
