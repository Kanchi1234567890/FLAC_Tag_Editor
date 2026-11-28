using FLAC_Tag_Editor.Models;
using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class TextSearchReplaceServiceTests
{
    private readonly TextSearchReplaceService _service = new();

    [Fact]
    public void ValidatePattern_WhenPlainTextOrValidRegex_ReturnsNull()
    {
        Assert.Null(_service.ValidatePattern(new SearchReplaceQuery { SearchPattern = "[invalid", UseRegex = false }));
        Assert.Null(_service.ValidatePattern(new SearchReplaceQuery { SearchPattern = @"^(\d+)\s*-\s*(.+)$", UseRegex = true }));
        Assert.Null(_service.ValidatePattern(new SearchReplaceQuery { SearchPattern = string.Empty, UseRegex = true }));
    }

    [Fact]
    public void ValidatePattern_WhenInvalidRegex_ReturnsErrorMessage()
    {
        var error = _service.ValidatePattern(new SearchReplaceQuery { SearchPattern = "(unclosed", UseRegex = true });

        Assert.NotNull(error);
    }

    [Fact]
    public void CountMatches_PlainTextRespectsIgnoreCase()
    {
        var ignoreCaseQuery = new SearchReplaceQuery { SearchPattern = "live", UseRegex = false, IgnoreCase = true };
        var caseSensitiveQuery = new SearchReplaceQuery { SearchPattern = "live", UseRegex = false, IgnoreCase = false };

        Assert.Equal(2, _service.CountMatches("Live at Tokyo (live)", ignoreCaseQuery));
        Assert.Equal(1, _service.CountMatches("Live at Tokyo (live)", caseSensitiveQuery));
    }

    [Fact]
    public void Replace_PlainTextReplacesAllOccurrences()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "feat.",
            Replacement = "ft.",
            UseRegex = false,
            IgnoreCase = true
        };

        var result = _service.Replace("Song FEAT. A (feat. B)", query);

        Assert.Equal("Song ft. A (ft. B)", result.ReplacedText);
        Assert.Equal(2, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_RegexSupportsCaptureGroups()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = @"^(\d{2})_(.+)$",
            Replacement = "$1 - $2",
            UseRegex = true,
            IgnoreCase = false,
            PreserveFileExtension = true
        };

        var result = _service.Replace("01_Opening.flac", query, isFileName: true);

        Assert.Equal("01 - Opening.flac", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_WhenPreserveFileExtensionIsTrue_DoesNotModifyFlacExtension()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "flac",
            Replacement = "audio",
            UseRegex = false,
            IgnoreCase = true,
            PreserveFileExtension = true
        };

        var count = _service.CountMatches("flac_track.flac", query, isFileName: true);
        var result = _service.Replace("flac_track.flac", query, isFileName: true);

        Assert.Equal(1, count);
        Assert.Equal("audio_track.flac", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_WhenPreserveFileExtensionIsFalse_ModifiesExtensionToo()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = ".flac",
            Replacement = ".FLAC",
            UseRegex = false,
            IgnoreCase = false,
            PreserveFileExtension = false
        };

        var result = _service.Replace("track.flac", query, isFileName: true);

        Assert.Equal("track.FLAC", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_WhenReplacementMatchesOriginal_SetsIsChangedFalse()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "Track",
            Replacement = "Track",
            UseRegex = false,
            IgnoreCase = false
        };

        var result = _service.Replace("Track 01", query);

        Assert.Equal("Track 01", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void Replace_WhenNoMatches_ReturnsOriginalUnchanged()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "NotFound",
            Replacement = "X",
            UseRegex = false
        };

        var result = _service.Replace("Hello World", query);

        Assert.Equal("Hello World", result.ReplacedText);
        Assert.Equal(0, result.MatchCount);
        Assert.False(result.IsChanged);
    }

    [Theory]
    [InlineData(InvalidFileNameCharMode.ConvertToFullWidth, "01 - A／B：C？.flac")]
    [InlineData(InvalidFileNameCharMode.ReplaceWithUnderscore, "01 - A_B_C_.flac")]
    [InlineData(InvalidFileNameCharMode.Remove, "01 - ABC.flac")]
    [InlineData(InvalidFileNameCharMode.None, "01 - A/B:C?.flac")]
    public void Replace_FileName_AppliesInvalidFileNameCharMode(
        InvalidFileNameCharMode mode,
        string expectedFileName)
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "Track",
            Replacement = "A/B:C?",
            UseRegex = false,
            PreserveFileExtension = true,
            InvalidFileNameCharMode = mode
        };

        var result = _service.Replace("01 - Track.flac", query, isFileName: true);

        Assert.Equal(expectedFileName, result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_FileName_DefaultsToNoneAndPreservesExtension()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "Title",
            Replacement = "Part 1 / Part 2"
        };

        Assert.Equal(InvalidFileNameCharMode.None, query.InvalidFileNameCharMode);

        var result = _service.Replace("01 - Title.flac", query, isFileName: true);

        Assert.Equal("01 - Part 1 / Part 2.flac", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_FileName_WithRegexCaptureGroup_SanitizesExpandedResult()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = @"^(\d{2})_(.+)$",
            Replacement = "$1: $2?",
            UseRegex = true,
            PreserveFileExtension = true,
            InvalidFileNameCharMode = InvalidFileNameCharMode.ConvertToFullWidth
        };

        var result = _service.Replace("01_Opening.flac", query, isFileName: true);

        Assert.Equal("01： Opening？.flac", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_NonFileNameTag_DoesNotSanitizeInvalidFileNameChars()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "and",
            Replacement = "/",
            InvalidFileNameCharMode = InvalidFileNameCharMode.ConvertToFullWidth
        };

        var result = _service.Replace("Rock and Roll", query, isFileName: false);

        Assert.Equal("Rock / Roll", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.True(result.IsChanged);
    }

    [Fact]
    public void Replace_FileName_WhenNoMatches_DoesNotModifyInput()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "Missing",
            Replacement = "X",
            InvalidFileNameCharMode = InvalidFileNameCharMode.ConvertToFullWidth
        };

        var result = _service.Replace("bad:name.flac", query, isFileName: true);

        Assert.Equal("bad:name.flac", result.ReplacedText);
        Assert.Equal(0, result.MatchCount);
        Assert.False(result.IsChanged);
    }

    [Fact]
    public void Replace_FileName_WhenSanitizedResultEqualsOriginal_SetsIsChangedFalse()
    {
        var query = new SearchReplaceQuery
        {
            SearchPattern = "A／B",
            Replacement = "A/B",
            InvalidFileNameCharMode = InvalidFileNameCharMode.ConvertToFullWidth
        };

        var result = _service.Replace("01 - A／B.flac", query, isFileName: true);

        Assert.Equal("01 - A／B.flac", result.ReplacedText);
        Assert.Equal(1, result.MatchCount);
        Assert.False(result.IsChanged);
    }
}
