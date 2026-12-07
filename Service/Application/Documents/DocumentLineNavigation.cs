using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace PdfMasterIndex.Service.Application.Documents;

internal readonly record struct LinePosition(int Page, int Line);

internal static class PdfTextLines
{
    internal static string[] GetLines(PdfDocument pdf, int page) =>
        GetLines(ContentOrderTextExtractor.GetText(pdf.GetPage(page)));

    internal static string[] GetLines(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines.ToArray();
    }
}

internal static class LineNavigation
{
    internal sealed record Group(LinePosition[] Lines, LinePosition? Before, LinePosition? After);

    internal static Group GetGroup(int pageCount, Func<int, string[]> getLines, LinePosition selected, int before, int after)
    {
        LinePosition? Move(LinePosition position, int direction)
        {
            var page = position.Page;
            var line = position.Line + direction;
            while (page >= 1 && page <= pageCount)
            {
                var count = getLines(page).Length;
                if (line >= 1 && line <= count) return new LinePosition(page, line);
                page += direction;
                if (page < 1 || page > pageCount) return null;
                line = direction > 0 ? 1 : getLines(page).Length;
            }
            return null;
        }

        var lines = new LinkedList<LinePosition>();
        lines.AddFirst(selected);
        var current = selected;
        for (var i = 0; i < before && Move(current, -1) is { } previous; i++)
        {
            lines.AddFirst(previous);
            current = previous;
        }
        var preceding = Move(current, -1);
        current = selected;
        for (var i = 0; i < after && Move(current, 1) is { } next; i++)
        {
            lines.AddLast(next);
            current = next;
        }
        return new Group(lines.ToArray(), preceding, Move(current, 1));
    }
}