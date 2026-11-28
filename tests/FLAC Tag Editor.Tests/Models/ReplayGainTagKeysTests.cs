using FLAC_Tag_Editor.Models;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Models;

public sealed class ReplayGainTagKeysTests
{
    [Theory]
    [InlineData("REPLAYGAIN_TRACK_GAIN", true)]
    [InlineData("replaygain_album_peak", true)]
    [InlineData("  REPLAYGAIN_REFERENCE_LOUDNESS  ", true)]
    [InlineData("REPLAYGAIN", false)]
    [InlineData("TITLE", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsReplayGainKey_MatchesPrefixCaseInsensitively(string? key, bool expected)
    {
        Assert.Equal(expected, ReplayGainTagKeys.IsReplayGainKey(key));
    }

    [Theory]
    [InlineData(-6.42, "-6.42 dB")]
    [InlineData(3.15, "+3.15 dB")]
    [InlineData(0.0, "+0.00 dB")]
    [InlineData(-0.004, "+0.00 dB")]
    [InlineData(0.004, "+0.00 dB")]
    [InlineData(-0.006, "-0.01 dB")]
    public void FormatGain_FormatsWithStandardPrecisionAndSign(double gainDb, string expected)
    {
        Assert.Equal(expected, ReplayGainTagKeys.FormatGain(gainDb));
    }

    [Theory]
    [InlineData(0.9876543, "0.987654")]
    [InlineData(1.0, "1.000000")]
    [InlineData(0.0, "0.000000")]
    [InlineData(-0.5, "0.000000")]
    [InlineData(double.NaN, "0.000000")]
    [InlineData(double.PositiveInfinity, "0.000000")]
    [InlineData(double.NegativeInfinity, "0.000000")]
    public void FormatPeak_FormatsNonFiniteAndNegativeAsZero(double peak, string expected)
    {
        Assert.Equal(expected, ReplayGainTagKeys.FormatPeak(peak));
    }
}
