using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Server;
using PdfMasterIndex.Service.Application.Documents;
using PdfMasterIndex.Service.Infrastructure.Persistence;

namespace PdfMasterIndex.Service.Presentation.Mcp;

[McpServerToolType]
public sealed class IndexMcpTools(IRepository repository, IDocumentService documentService, DocumentExcerptService excerptService)
{
    [McpServerTool(Name = "list_index_catalog"), Description("Lists indexed documents, available tags, and scanned directories. Returns identifiers for use as search filters.")]
    public async Task<IndexCatalog> ListIndexCatalog(CancellationToken cancellationToken)
    {
        var documents = await repository.Documents.AsNoTracking()
                                       .OrderBy(x => x.Name)
                                       .ThenBy(x => x.Id)
                                       .Select(x => new CatalogDocument(x.Id, x.Name, x.FilePath, x.ScanPath.Id, x.ScanPath.Name))
                                       .ToArrayAsync(cancellationToken);
        var filters = await ListTagsAndDirectoriesAsync(cancellationToken);

        return new IndexCatalog(documents, filters.Tags, filters.Directories);
    }

    [McpServerTool(Name = "list_tags_and_directories"), Description("Lists all available tags and scanned directories. Use their IDs to narrow search results thematically by passing tag IDs and directory IDs to search_documents.")]
    public Task<IndexFilters> ListTagsAndDirectories(CancellationToken cancellationToken) =>
        ListTagsAndDirectoriesAsync(cancellationToken);

    private async Task<IndexFilters> ListTagsAndDirectoriesAsync(CancellationToken cancellationToken)
    {
        var tags = await repository.Tags.AsNoTracking()
                                  .OrderBy(x => x.Value)
                                  .Select(x => new CatalogTag(x.Id, x.Value))
                                  .ToArrayAsync(cancellationToken);
        var directories = await repository.ScanPaths.AsNoTracking()
                                          .OrderBy(x => x.Name)
                                          .ThenBy(x => x.Id)
                                          .Select(x => new CatalogDirectory(x.Id, x.Name, x.Path))
                                          .ToArrayAsync(cancellationToken);

        return new IndexFilters(tags, directories);
    }

    [McpServerTool(Name = "search_documents"), Description("Searches indexed words by a single word or word fragment (no phrases or whitespace) and returns matching document IDs, directory IDs, page and line coordinates, and the matching PDF text line when available. Tag and directory filters are optional; tagMode is 'or' or 'and'.")]
    public async Task<SearchHit[]> SearchDocuments(
        [Description("A single word or word fragment to find in the index; whitespace and multi-word phrases are not allowed.")] string query,
        [Description("Optional directory IDs from list_tags_and_directories to narrow results by directory.")] Guid[]? directoryIds = null,
        [Description("Optional tag IDs from list_tags_and_directories to narrow results by topic.")] Guid[]? tagIds = null,
        [Description("Use 'or' to match any selected tag or 'and' to require all selected tags; defaults to 'or'.")] string tagMode = "or",
        [Description("Maximum number of matching occurrences to return (1–100; defaults to 50). ")] int maxHits = 50,
        CancellationToken cancellationToken = default)
    {
        if (maxHits is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(maxHits), "maxHits must be between 1 and 100.");
        if (!string.Equals(tagMode, "or", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(tagMode, "and", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("tagMode must be 'or' or 'and'.", nameof(tagMode));
        }

        if (string.IsNullOrWhiteSpace(query)) return [];
        query = query.Trim();
        if (query.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("query must be a single word or word fragment without whitespace.", nameof(query));
        }

        var search = repository.Occurrences
                                                  .AsNoTracking()
                                                  .Include(x => x.Word)
                                                  .Include(x => x.Document)
                                                  .ThenInclude(x => x.ScanPath)
                                                  .Where(x => x.Word.Value.Contains(query));
        if (directoryIds is { Length: > 0 })
        {
            search = search.Where(x => directoryIds.Contains(x.Document.ScanPath.Id));
        }

        var selectedTags = tagIds?.Distinct().ToArray() ?? [];
        if (selectedTags.Length > 0)
        {
            search = search.Include(x => x.Document.Tags)
                           .Include(x => x.Document.ScanPath.Tags);
            if (string.Equals(tagMode, "and", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var tagId in selectedTags)
                {
                    var requiredTagId = tagId;
                    search = search.Where(x => x.Document.Tags.Any(tag => tag.Id == requiredTagId) ||
                                               x.Document.ScanPath.Tags.Any(tag => tag.Id == requiredTagId));
                }
            }
            else
            {
                search = search.Where(x => x.Document.Tags.Any(tag => selectedTags.Contains(tag.Id)) ||
                                           x.Document.ScanPath.Tags.Any(tag => selectedTags.Contains(tag.Id)));
            }
        }

        var occurrences = await search.OrderByDescending(x => x.Word.Value == query)
                                      .ThenBy(x => x.Word.Value)
                                      .ThenBy(x => x.Document.Name)
                                      .ThenBy(x => x.DocumentPosition)
                                      .Take(maxHits)
                                      .ToArrayAsync(cancellationToken);

        var lineTexts = new Dictionary<(Guid DocumentId, int Page, int Line), string?>();
        var unavailableDocuments = new HashSet<Guid>();
        foreach (var documentOccurrences in occurrences.Where(x => x.Line.HasValue).GroupBy(x => x.DocumentId))
        {
            try
            {
                using var opened = await documentService.OpenPdfAsync(documentOccurrences.Key);
                if (opened == null)
                {
                    unavailableDocuments.Add(documentOccurrences.Key);
                    continue;
                }

                var pages = new Dictionary<int, string[]>();
                foreach (var occurrence in documentOccurrences)
                {
                    var key = (occurrence.DocumentId, occurrence.Page, occurrence.Line!.Value);
                    if (occurrence.Page < 1 || occurrence.Page > opened.Document.NumberOfPages)
                    {
                        lineTexts[key] = null;
                        continue;
                    }

                    var lines = pages.TryGetValue(occurrence.Page, out var cached)
                        ? cached
                        : pages[occurrence.Page] = PdfTextLines.GetLines(opened.Document, occurrence.Page);
                    lineTexts[key] = occurrence.Line.Value <= lines.Length ? lines[occurrence.Line.Value - 1] : null;
                }
            }
            catch (Exception exception) when (IsPdfReadError(exception))
            {
                unavailableDocuments.Add(documentOccurrences.Key);
            }
        }

        return occurrences.Select(occurrence =>
        {
            string? lineText = null;
            string? lineTextUnavailableReason = null;
            if (occurrence.Line is not { } line)
            {
                lineTextUnavailableReason = "This occurrence was indexed before line coordinates were recorded.";
            }
            else if (lineTexts.TryGetValue((occurrence.DocumentId, occurrence.Page, line), out lineText))
            {
                if (lineText == null)
                {
                    lineTextUnavailableReason = unavailableDocuments.Contains(occurrence.DocumentId)
                        ? "The original PDF is unavailable or unreadable."
                        : "The indexed page or line is no longer present in the PDF.";
                }
            }
            else
            {
                lineTextUnavailableReason = "The original PDF is unavailable or unreadable.";
            }

            return new SearchHit(
                occurrence.Word.Value,
                occurrence.DocumentId,
                occurrence.Document.Name,
                occurrence.Document.ScanPath.Id,
                occurrence.Document.ScanPath.Name,
                occurrence.Page,
                occurrence.Line,
                lineText,
                lineTextUnavailableReason);
        }).ToArray();
    }

    [McpServerTool(Name = "read_document_excerpt"), Description("Reads a line and nearby context from an indexed PDF. Page and line numbers are one-based; before and after each default to five lines and are limited to 20.")]
    public Task<DocumentExcerptResult> ReadDocumentExcerpt(
        [Description("Document ID returned by list_index_catalog or search_documents.")] Guid documentId,
        [Description("One-based PDF page number.")] int page,
        [Description("One-based extracted-text line number.")] int line,
        [Description("Number of preceding lines to include (0–20, defaults to 5). ")] int before = 5,
        [Description("Number of following lines to include (0–20, defaults to 5). ")] int after = 5) =>
        excerptService.ReadAsync(documentId, page, line, before, after);

    private static bool IsPdfReadError(Exception exception) =>
        exception is FileNotFoundException or DirectoryNotFoundException or IOException or UnauthorizedAccessException or UglyToad.PdfPig.Core.PdfDocumentFormatException;
}

public sealed record IndexCatalog(CatalogDocument[] Documents, CatalogTag[] Tags, CatalogDirectory[] Directories);

public sealed record IndexFilters(CatalogTag[] Tags, CatalogDirectory[] Directories);

public sealed record CatalogDocument(Guid Id, string Name, string RelativePath, Guid DirectoryId, string DirectoryName);

public sealed record CatalogTag(Guid Id, string Name);

public sealed record CatalogDirectory(Guid Id, string Name, string Path);

public sealed record SearchHit(
    string Word,
    Guid DocumentId,
    string DocumentName,
    Guid DirectoryId,
    string DirectoryName,
    int Page,
    int? Line,
    string? LineText,
    string? LineTextUnavailableReason);