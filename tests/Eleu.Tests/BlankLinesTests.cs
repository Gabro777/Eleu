using System.Text;
using Eleu.Braille;

namespace Eleu.Tests;

/// <summary>The empty lines left in the text (to space out notes or an outline) stay blank lines on the Braille page.</summary>
public class BlankLinesTests
{
    private const char V = BrailleTranslator.EmptyCell;

    private static readonly string A = new((char)0x2801, 3), B = new((char)0x2803, 3), C = new((char)0x2809, 3);

    private static readonly PageFormat Format = new(20, 25) { ParagraphIndent = 0 };

    private static BrailleParagraph Empty() => new("");

    [Fact]
    public void OneAndTwoEmptyLines_SameNumberOfBlankLines()
    {
        BrailleParagraph[] text = [new(A), Empty(), new(B), Empty(), Empty(), new(C)];
        var page = Paginator.Paginate(text, Format).Single();
        Assert.Equal([A, "", B, "", "", C], page);
    }

    [Fact]
    public void ParagraphOfSpacesOnly_IsABlankLine()
    {
        BrailleParagraph[] text = [new(A), new(new string(V, 4)), new(B)];
        Assert.Equal([A, "", B], Paginator.Paginate(text, Format).Single());
    }

    [Fact]
    public void AtTheStartAndAtTheEnd_NotKept()
    {
        BrailleParagraph[] text = [Empty(), Empty(), new(A), Empty(), Empty()];
        Assert.Equal([A], Paginator.Paginate(text, Format).Single());
    }

    [Fact]
    public void BeforeAHeading_TheUsualBlankLine_NotTwo()
    {
        BrailleParagraph[] withEmpty = [new(A), Empty(), new(B, IsHeading: true, Level: 1), new(C)];
        BrailleParagraph[] without = [new(A), new(B, IsHeading: true, Level: 1), new(C)];
        Assert.Equal([A, "", B, C], Paginator.Paginate(withEmpty, Format).Single());
        Assert.Equal([A, "", B, C], Paginator.Paginate(without, Format).Single());
    }

    [Fact]
    public void BeforeAPageBreak_NotKept()
    {
        BrailleParagraph[] text = [new(A), Empty(), Empty(), new(B, NewPage: true)];
        var pages = Paginator.Paginate(text, Format);
        Assert.Equal(new List<List<string>> { new() { A }, new() { B } }, pages);
    }

    [Fact]
    public void AtTheTopOfANewPage_Dropped()
    {
        // 3 lines per page: A B C fill the first one, the empty line would be the first line of the second.
        var format = new PageFormat(20, 3) { ParagraphIndent = 0 };
        BrailleParagraph[] text = [new(A), new(B), new(C), Empty(), new(A)];
        Assert.Equal(new List<List<string>> { new() { A, B, C }, new() { A } }, Paginator.Paginate(text, format));
    }

    [Fact]
    public void DoubleSpacing_EmptyLineAddsToTheSpacing()
    {
        BrailleParagraph[] text = [new(A), new(B), Empty(), new(C)];
        var page = Paginator.Paginate(text, Format with { DoubleSpacing = true }).Single();
        // (double spacing also puts its blank line after the last line)
        Assert.Equal([A, "", B, "", "", C], page.Take(6));
    }

    [Fact]
    public void Fold_TwoEmptyLinesInARow_BothKept()
    {
        // The fold is on lines 11 and 12 of 25: the empty lines come well before it.
        BrailleParagraph[] text = [new(A), Empty(), Empty(), new(B)];
        var page = Paginator.Paginate(text, Format with { FoldInHalf = true }).Single();
        Assert.Equal([A, "", "", B], page);
    }

    [Fact]
    public void Brf_AndIndexJob_BlankLinesAreEmptyCrLf()
    {
        BrailleParagraph[] text = [new(A), Empty(), Empty(), new(B)];
        var pages = Paginator.Paginate(text, Format);
        var brf = BrfFormat.Text(pages);
        Assert.Equal("AAA\r\n\r\n\r\nBBB\r\n\f", brf);

        var job = IndexBraille.Job(BrfFormat.Byte(pages), Format, 1);
        var body = Encoding.ASCII.GetString(job);
        Assert.EndsWith("AAA\r\n\r\n\r\nBBB\r\n\f\u001a", body);
    }
}
