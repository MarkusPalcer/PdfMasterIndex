namespace PdfMasterIndex.Service.Application.Documents;

public class DocumentExcerptService(IDocumentService documentService)
{
    private const int MaximumContextLines = 20;

    public async Task<DocumentExcerptResult> ReadAsync(Guid documentId, int page, int line, int before = 5, int after = 5)
    {
        if (before is < 0 or > MaximumContextLines || after is < 0 or > MaximumContextLines)
        {
            return new(documentId, false, $"before and after must each be between 0 and {MaximumContextLines}.", [], false, false);
        }

        if (page < 1 || line < 1)
        {
            return new(documentId, false, "Page and line numbers are one-based and must be positive.", [], false, false);
        }

        try
        {
            using var opened = await documentService.OpenPdfAsync(documentId);
            if (opened == null) return new(documentId, false, "Document not found or unavailable.", [], false, false);

            var pdf = opened.Document;
            if (page > pdf.NumberOfPages) return new(documentId, false, "Page not found.", [], false, false);

            var pages = new Dictionary<int, string[]>();
            string[] GetLines(int pageNumber) => pages.TryGetValue(pageNumber, out var cached)
                ? cached : pages[pageNumber] = PdfTextLines.GetLines(pdf, pageNumber);

            if (line > GetLines(page).Length) return new(documentId, false, "Line not found.", [], false, false);

            var group = LineNavigation.GetGroup(pdf.NumberOfPages, GetLines, new LinePosition(page, line), before, after);
            var lines = group.Lines.Select(position => new ExcerptLine(position.Page, position.Line, GetLines(position.Page)[position.Line - 1])).ToArray();
            return new(documentId, true, null, lines, group.Before.HasValue, group.After.HasValue);
        }
        catch (Exception exception) when (IsPdfReadError(exception))
        {
            return new(documentId, false, "Unable to read the PDF document.", [], false, false);
        }
    }

    private static bool IsPdfReadError(Exception exception) =>
        exception is FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException or UglyToad.PdfPig.Core.PdfDocumentFormatException;
}

public sealed record DocumentExcerptResult(
    Guid DocumentId,
    bool Found,
    string? Message,
    ExcerptLine[] Lines,
    bool HasBefore,
    bool HasAfter);

public sealed record ExcerptLine(int Page, int Line, string Text);