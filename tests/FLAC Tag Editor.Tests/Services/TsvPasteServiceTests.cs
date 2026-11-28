using FLAC_Tag_Editor.Models;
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

    [Theory]
    [InlineData("PreserveColumnPositions", true, TsvPasteReadOnlyColumnMode.PreserveColumnPositions)]
    [InlineData("preservecolumnpositions", true, TsvPasteReadOnlyColumnMode.PreserveColumnPositions)]
    [InlineData("SkipReadOnlyColumns", true, TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns)]
    [InlineData("  skipreadonlycolumns  ", true, TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns)]
    [InlineData("", false, TsvPasteReadOnlyColumnMode.PreserveColumnPositions)]
    [InlineData(null, false, TsvPasteReadOnlyColumnMode.PreserveColumnPositions)]
    [InlineData("UnknownMode", false, TsvPasteReadOnlyColumnMode.PreserveColumnPositions)]
    public void TryParseSettingKey_ParsesAndFallsBackToDefault(
        string? rawKey,
        bool expectedParsed,
        TsvPasteReadOnlyColumnMode expectedMode)
    {
        var parsed = TsvPasteReadOnlyColumnModeExtensions.TryParseSettingKey(rawKey, out var actualMode);

        Assert.Equal(expectedParsed, parsed);
        Assert.Equal(expectedMode, actualMode);
    }

    [Fact]
    public void BuildColumnPlan_PreserveMode_MapsOneToOneIncludingReadOnlyColumns()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist),
            TrackGridColumnId.ForCustomTag("LABEL")
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 0,
            cellCount: 4,
            TsvPasteReadOnlyColumnMode.PreserveColumnPositions);

        Assert.Equal(0, plan.TruncatedCellCount);
        Assert.Equal(0, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [
                new TsvPasteColumnMapping(0, 0, TrackGridColumnId.ForStandard(TrackGridColumnKind.Title)),
                new TsvPasteColumnMapping(1, 1, TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration)),
                new TsvPasteColumnMapping(2, 2, TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist)),
                new TsvPasteColumnMapping(3, 3, TrackGridColumnId.ForCustomTag("LABEL"))
            ],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_PreserveMode_TruncatesExcessCells()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist)
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 1,
            cellCount: 3,
            TsvPasteReadOnlyColumnMode.PreserveColumnPositions);

        Assert.Equal(2, plan.TruncatedCellCount);
        Assert.Equal(0, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [new TsvPasteColumnMapping(0, 1, TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist))],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_SkipMode_BypassesSingleAndConsecutiveReadOnlyColumns()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.FileName),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artwork),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Dirty),
            TrackGridColumnId.ForCustomTag("LABEL")
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 0,
            cellCount: 3,
            TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        Assert.Equal(0, plan.TruncatedCellCount);
        Assert.Equal(4, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [
                new TsvPasteColumnMapping(0, 0, TrackGridColumnId.ForStandard(TrackGridColumnKind.Title)),
                new TsvPasteColumnMapping(1, 4, TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist)),
                new TsvPasteColumnMapping(2, 6, TrackGridColumnId.ForCustomTag("LABEL"))
            ],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_SkipMode_WhenNoReadOnlyColumnCrossed_BypassedCountIsZero()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Album)
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 0,
            cellCount: 2,
            TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        Assert.Equal(0, plan.TruncatedCellCount);
        Assert.Equal(0, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [
                new TsvPasteColumnMapping(0, 0, TrackGridColumnId.ForStandard(TrackGridColumnKind.Title)),
                new TsvPasteColumnMapping(1, 1, TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist))
            ],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_SkipMode_WhenStartColumnIsReadOnly_AdvancesToNextEditableColumn()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.FileName),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist)
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 1,
            cellCount: 2,
            TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        Assert.Equal(1, plan.TruncatedCellCount);
        Assert.Equal(2, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [new TsvPasteColumnMapping(0, 3, TrackGridColumnId.ForStandard(TrackGridColumnKind.Artist))],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_SkipMode_WhenOnlyTrailingReadOnlyColumnsRemain_DoesNotCountTrailingAsBypassed()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Title),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.FileName)
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 0,
            cellCount: 3,
            TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        Assert.Equal(2, plan.TruncatedCellCount);
        Assert.Equal(0, plan.BypassedReadOnlyColumnCount);
        Assert.Equal(
            [new TsvPasteColumnMapping(0, 0, TrackGridColumnId.ForStandard(TrackGridColumnKind.Title))],
            plan.Mappings);
    }

    [Fact]
    public void BuildColumnPlan_SkipMode_WhenNoEditableColumnExists_TruncatesAllCells()
    {
        TrackGridColumnId[] columns =
        [
            TrackGridColumnId.ForStandard(TrackGridColumnKind.Duration),
            TrackGridColumnId.ForStandard(TrackGridColumnKind.FileName)
        ];

        var plan = _service.BuildColumnPlan(
            columns,
            startColumnIndex: 0,
            cellCount: 2,
            TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);

        Assert.Empty(plan.Mappings);
        Assert.Equal(2, plan.TruncatedCellCount);
        Assert.Equal(0, plan.BypassedReadOnlyColumnCount);
    }

    [Fact]
    public void BuildColumnPlan_WhenCellCountIsZeroOrStartOutOfRange_ReturnsSafeResult()
    {
        TrackGridColumnId[] columns = [TrackGridColumnId.ForStandard(TrackGridColumnKind.Title)];

        var emptyPlan = _service.BuildColumnPlan(columns, 0, 0, TsvPasteReadOnlyColumnMode.SkipReadOnlyColumns);
        Assert.Empty(emptyPlan.Mappings);
        Assert.Equal(0, emptyPlan.TruncatedCellCount);

        var outOfRangePlan = _service.BuildColumnPlan(columns, 5, 2, TsvPasteReadOnlyColumnMode.PreserveColumnPositions);
        Assert.Empty(outOfRangePlan.Mappings);
        Assert.Equal(2, outOfRangePlan.TruncatedCellCount);
    }
}
