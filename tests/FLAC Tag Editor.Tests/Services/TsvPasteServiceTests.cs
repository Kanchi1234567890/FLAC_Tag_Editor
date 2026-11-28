using FLAC_Tag_Editor.Services.Implementations;
using Xunit;

namespace FLAC_Tag_Editor.Tests.Services;

public sealed class TsvPasteServiceTests
{
    private readonly TsvPasteService _service = new();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Parse_WhenNullOrEmpty_ReturnsEmpty(string? input)
    {
        var result = _service.Parse(input);

        Assert.Empty(result);
    }

    [Fact]
    public void Parse_StandardGridWithTrailingCrLf_ParsesRowsAndCells()
    {
        var raw = "Title 1\tArtist 1\tAlbum 1\r\nTitle 2\tArtist 2\tAlbum 2\r\n";

        var result = _service.Parse(raw);

        Assert.Equal(2, result.Count);
        Assert.Equal(["Title 1", "Artist 1", "Album 1"], result[0]);
        Assert.Equal(["Title 2", "Artist 2", "Album 2"], result[1]);
    }

    [Fact]
    public void Parse_SupportsLfAndCrLineEndingsWithoutTrailingNewline()
    {
        var raw = "A\tB\nC\tD\rE\tF";

        var result = _service.Parse(raw);

        Assert.Equal(3, result.Count);
        Assert.Equal(["A", "B"], result[0]);
        Assert.Equal(["C", "D"], result[1]);
        Assert.Equal(["E", "F"], result[2]);
    }

    [Fact]
    public void Parse_QuotedCellWithNewlinesTabsAndEscapedQuotes_UnescapesCorrectly()
    {
        var raw = "\"Line 1\r\nLine 2\"\t\"Has\tTab\"\t\"Say \"\"Hello\"\"\"\r\nNext\tRow\tEnd";

        var result = _service.Parse(raw);

        Assert.Equal(2, result.Count);
        Assert.Equal(["Line 1\nLine 2", "Has\tTab", "Say \"Hello\""], result[0]);
        Assert.Equal(["Next", "Row", "End"], result[1]);
    }

    [Fact]
    public void Parse_PreservesEmptyCellsAtStartMiddleAndEnd()
    {
        var raw = "\tMiddle\t\r\nFirst\t\tLast";

        var result = _service.Parse(raw);

        Assert.Equal(2, result.Count);
        Assert.Equal(["", "Middle", ""], result[0]);
        Assert.Equal(["First", "", "Last"], result[1]);
    }

    [Fact]
    public void Parse_SingleTrailingTabCreatesSecondEmptyCell()
    {
        var result = _service.Parse("OnlyFirst\t");

        Assert.Single(result);
        Assert.Equal(["OnlyFirst", ""], result[0]);
    }
}
