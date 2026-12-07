using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PdfMasterIndex.Service.Domain.Index;
using PdfMasterIndex.Service.Infrastructure.Persistence;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DocumentNavigation.Tests")]

namespace PdfMasterIndex.Service.Presentation.v1;

[ApiController]
public class DocumentController(IRepository repository) : ControllerBase
{
    [HttpGet("/api/v1/documents")]
    public async Task<Document[]> Get() => await repository.Documents.ToArrayAsync();
    
    [HttpGet("/api/v1/documents/{id}")]
    public async Task<IActionResult> Get(Guid id)
    {
        var result = await repository.Documents
                                     .Include(x => x.ScanPath)
                                     .SingleOrDefaultAsync(x => x.Id == id);

        if (result == null)
        {
            return NotFound();
        }

        var filePath = Path.Combine(result.ScanPath.Path, result.FilePath);

        if (!System.IO.File.Exists(filePath))
        {
            return NotFound();
        }

        var stream = System.IO.File.OpenRead(filePath);
        return File(stream, "application/pdf", result.Name);
    }

    [HttpGet("/api/v1/documents/{id}/pages")]
    public Task<IActionResult> GetPages(Guid id) => WithPdf(id, pdf =>
        Ok(new { pageCount = pdf.NumberOfPages }));

    [HttpGet("/api/v1/documents/{id}/pages/{page}")]
    public Task<IActionResult> GetPage(Guid id, int page) => WithPdf(id, pdf =>
    {
        if (page < 1) return BadRequest("Page numbers are one-based.");
        if (page > pdf.NumberOfPages) return NotFound();

        var text = ContentOrderTextExtractor.GetText(pdf.GetPage(page));
        return Ok(new { page, text, lines = GetLines(text), links = new { lines = $"/api/v1/documents/{id}/pages/{page}/lines" } });
    });

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines")]
    public Task<IActionResult> GetLineCount(Guid id, int page) => WithPdf(id, pdf =>
    {
        if (page < 1) return BadRequest("Page numbers are one-based.");
        if (page > pdf.NumberOfPages) return NotFound();
        var lineCount = GetLines(pdf, page).Length;
        return Ok(new
        {
            page,
            lineCount,
            links = new { lines = Enumerable.Range(1, lineCount).Select(line => LinePath(id, new LinePosition(page, line))).ToArray() }
        });
    });

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}")]
    public Task<IActionResult> GetLine(Guid id, int page, int line) => WithPdf(id, pdf =>
        LineResult(pdf, id, page, line, 0));

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}/around")]
    public Task<IActionResult> GetLinesAround(Guid id, int page, int line) => WithPdf(id, pdf =>
        GroupResult(pdf, id, page, line, 5, 5));

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}/before")]
    public Task<IActionResult> GetLinesBefore(Guid id, int page, int line) => WithPdf(id, pdf =>
        GroupResult(pdf, id, page, line, 5, 0));

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}/after")]
    public Task<IActionResult> GetLinesAfter(Guid id, int page, int line) => WithPdf(id, pdf =>
        GroupResult(pdf, id, page, line, 0, 5));

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}/previous")]
    public Task<IActionResult> GetPreviousLine(Guid id, int page, int line) => WithPdf(id, pdf =>
        LineResult(pdf, id, page, line, -1));

    [HttpGet("/api/v1/documents/{id}/pages/{page}/lines/{line}/next")]
    public Task<IActionResult> GetNextLine(Guid id, int page, int line) => WithPdf(id, pdf =>
        LineResult(pdf, id, page, line, 1));

    private IActionResult LineResult(PdfDocument pdf, Guid id, int page, int line, int direction)
    {
        if (page < 1 || line < 1) return BadRequest("Page and line numbers are one-based.");
        if (page > pdf.NumberOfPages) return NotFound();

        var lines = GetLines(pdf, page);
        if (line > lines.Length) return NotFound();

        if (direction != 0)
        {
            line += direction;
            while (line < 1 || line > lines.Length)
            {
                page += direction;
                if (page < 1 || page > pdf.NumberOfPages) return NotFound();
                lines = GetLines(pdf, page);
                line = direction > 0 ? 1 : lines.Length;
            }
        }

        var path = LinePath(id, new LinePosition(page, line));
        return Ok(new { page, line, text = lines[line - 1], links = new { around = path + "/around", before = path + "/before", after = path + "/after" } });
    }

    private IActionResult GroupResult(PdfDocument pdf, Guid id, int page, int line, int before, int after)
    {
        if (page < 1 || line < 1) return BadRequest("Page and line numbers are one-based.");
        if (page > pdf.NumberOfPages) return NotFound();

        var cache = new Dictionary<int, string[]>();
        string[] Lines(int number) => cache.TryGetValue(number, out var value)
            ? value : cache[number] = GetLines(pdf, number);
        if (line > Lines(page).Length) return NotFound();

        var group = LineNavigation.GetGroup(pdf.NumberOfPages, Lines, new LinePosition(page, line), before, after);
        string? Link(LinePosition? position, string suffix) => position is { } p ? LinePath(id, p) + suffix : null;
        return Ok(new
        {
            lines = group.Lines.Select(p => new { page = p.Page, line = p.Line, text = Lines(p.Page)[p.Line - 1] }).ToArray(),
            links = new { before = Link(group.Before, "/before"), after = Link(group.After, "/after") }
        });
    }

    private static string LinePath(Guid id, LinePosition position) =>
        $"/api/v1/documents/{id}/pages/{position.Page}/lines/{position.Line}";

    private static string[] GetLines(PdfDocument pdf, int page) =>
        GetLines(ContentOrderTextExtractor.GetText(pdf.GetPage(page)));

    private static string[] GetLines(string text)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines.ToArray();
    }

    private async Task<IActionResult> WithPdf(Guid id, Func<PdfDocument, IActionResult> action)
    {
        var document = await repository.Documents.Include(x => x.ScanPath).SingleOrDefaultAsync(x => x.Id == id);
        if (document == null) return NotFound();

        var filePath = Path.Combine(document.ScanPath.Path, document.FilePath);
        try
        {
            using var pdf = PdfDocument.Open(filePath);
            return action(pdf);
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
        catch (DirectoryNotFoundException)
        {
            return NotFound();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or UglyToad.PdfPig.Core.PdfDocumentFormatException)
        {
            return Problem("Unable to read the PDF document.");
        }
    }

    [HttpGet("/api/v1/documents/{id}/tags")]
    public async Task<ActionResult<string[]>> GetTags(Guid id)
    {
        var result = await repository.Documents
                                     .Include(x => x.Tags)
                                     .SingleOrDefaultAsync(x => x.Id == id);

        if (result == null)
        {
            return NotFound();
        }

        return Ok(result.Tags.Select(t => t.Value).ToArray());
    }

    [HttpPost("/api/v1/documents/{id}/tags/{tag}")]
    public async Task<IActionResult> AddTag(Guid id, string tag)
    {
        var existing = await repository.Documents
                                     .Include(x => x.Tags)
                                     .SingleOrDefaultAsync(x => x.Id == id);

        if (existing == null) return NotFound();
        if (existing.Tags.Any(t => t.Value == tag)) return NoContent();

        var tagEntity = (await repository.ProcessTags([tag])).First();
        existing.Tags.Add(tagEntity);
        await repository.SaveChangesAsync();

        return NoContent();
    }

    [HttpDelete("/api/v1/documents/{id}/tags/{tag}")]
    public async Task<IActionResult> RemoveTag(Guid id, string tag)
    {
        var existing = await repository.Documents
                                       .Include(x => x.Tags)
                                       .SingleOrDefaultAsync(x => x.Id == id);
        if (existing == null) return NotFound();
        
        var tagToRemove = existing.Tags.FirstOrDefault(t => t.Value == tag);
        if (tagToRemove == null) return NoContent();

        existing.Tags.Remove(tagToRemove);
        await repository.SaveChangesAsync();
        
        return NoContent();
    }
}

internal readonly record struct LinePosition(int Page, int Line);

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