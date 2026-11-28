using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class FlacFileNameValidatorTests
{
    [Theory]
    [InlineData("01 - Track Title.flac")]
    [InlineData("UPPERCASE.FLAC")]
    [InlineData("日本語ファイル名.flac")]
    public void Validate_WhenValid_ReturnsValid(string fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_WhenBlank_ReturnsInvalid(string? fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorMessage);
    }

    [Fact]
    public void Validate_WhenLengthExceeds255_ReturnsInvalid()
    {
        var tooLong = new string('a', 251) + ".flac";

        var result = FlacFileNameValidator.Validate(tooLong);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("track.flac.")]
    [InlineData("track.flac ")]
    public void Validate_WhenTrailingDotOrSpace_ReturnsInvalid(string fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("a/b.flac")]
    [InlineData("a\\b.flac")]
    [InlineData("a:b.flac")]
    [InlineData("a*b.flac")]
    [InlineData("a?b.flac")]
    [InlineData("a\"b.flac")]
    [InlineData("a<b.flac")]
    [InlineData("a>b.flac")]
    [InlineData("a|b.flac")]
    [InlineData("a\tb.flac")]
    public void Validate_WhenContainsInvalidOrControlChars_ReturnsInvalid(string fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("track.mp3")]
    [InlineData("track")]
    [InlineData(".flac")]
    [InlineData("   .flac")]
    public void Validate_WhenExtensionOrBaseNameInvalid_ReturnsInvalid(string fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("CON.flac")]
    [InlineData("nul.flac")]
    [InlineData("COM1.flac")]
    [InlineData("lpt9.flac")]
    [InlineData("AUX .flac")]
    public void Validate_WhenReservedWindowsDeviceName_ReturnsInvalid(string fileName)
    {
        var result = FlacFileNameValidator.Validate(fileName);

        Assert.False(result.IsValid);
    }
}
