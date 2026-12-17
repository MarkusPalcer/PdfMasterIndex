using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NUnit.Framework;
using PdfMasterIndex.Service.Application.Documents;
using PdfMasterIndex.Service.Domain.Index;
using PdfMasterIndex.Service.Infrastructure.Persistence;
using PdfMasterIndex.Service.Presentation.Mcp;

namespace PdfMasterIndex.Service.Tests;

[TestFixture]
public class IndexMcpToolsTests
{
    private MasterIndexDbContext context = null!;
    private IDocumentService documentService = null!;
    private IndexMcpTools tools = null!;
    private Guid firstDirectoryId;
    private Guid secondDirectoryId;
    private Guid sharedTagId;
    private Guid documentTagId;
    private Guid firstDocumentId;
    private Guid secondDocumentId;

    [SetUp]
    public async Task SetUp()
    {
        var options = new DbContextOptionsBuilder<MasterIndexDbContext>()
                      .UseInMemoryDatabase(Guid.NewGuid().ToString())
                      .Options;
        context = new MasterIndexDbContext(options);
        documentService = Substitute.For<IDocumentService>();
        documentService.OpenPdfAsync(Arg.Any<Guid>()).Returns(Task.FromResult<OpenedPdf?>(null));

        var sharedTag = new Tag { Id = Guid.NewGuid(), Value = "department" };
        var documentTag = new Tag { Id = Guid.NewGuid(), Value = "reviewed" };
        var firstDirectory = new ScanPath
        {
            Id = Guid.NewGuid(), Name = "Contracts", Path = "documents/contracts", Tags = [sharedTag]
        };
        var secondDirectory = new ScanPath
        {
            Id = Guid.NewGuid(), Name = "Reports", Path = "documents/reports", Tags = [sharedTag]
        };
        var firstDocument = new Document
        {
            Id = Guid.NewGuid(), Name = "invoice-a.pdf", FilePath = "2026/invoice-a.pdf", Hash = "hash-a",
            ScanPath = firstDirectory, Tags = [documentTag]
        };
        var secondDocument = new Document
        {
            Id = Guid.NewGuid(), Name = "invoice-b.pdf", FilePath = "2026/invoice-b.pdf", Hash = "hash-b",
            ScanPath = secondDirectory
        };
        var word = new Word { Id = Guid.NewGuid(), Value = "invoice" };
        context.AddRange(
            firstDirectory,
            secondDirectory,
            firstDocument,
            secondDocument,
            word,
            new Occurrence
            {
                Id = Guid.NewGuid(), Word = word, Document = firstDocument, Page = 2, Line = null, DocumentPosition = 1
            },
            new Occurrence
            {
                Id = Guid.NewGuid(), Word = word, Document = secondDocument, Page = 1, Line = 1, DocumentPosition = 2
            });
        await context.SaveChangesAsync();

        firstDirectoryId = firstDirectory.Id;
        secondDirectoryId = secondDirectory.Id;
        sharedTagId = sharedTag.Id;
        documentTagId = documentTag.Id;
        firstDocumentId = firstDocument.Id;
        secondDocumentId = secondDocument.Id;
        var repository = new Repository(context, NullLogger<Repository>.Instance);
        tools = new IndexMcpTools(repository, documentService, new DocumentExcerptService(documentService));
    }

    [TearDown]
    public void TearDown()
    {
        context.Dispose();
    }

    [Test]
    public async Task Catalog_lists_document_tags_and_directories_with_filter_identifiers()
    {
        var catalog = await tools.ListIndexCatalog(CancellationToken.None);

        catalog.Documents.Should().HaveCount(2);
        catalog.Documents.Should().Contain(document => document.Id == firstDocumentId && document.RelativePath == "2026/invoice-a.pdf");
        catalog.Tags.Should().Contain(tag => tag.Id == sharedTagId && tag.Name == "department");
        catalog.Tags.Should().Contain(tag => tag.Id == documentTagId && tag.Name == "reviewed");
        catalog.Directories.Should().Contain(directory => directory.Id == firstDirectoryId && directory.Name == "Contracts");
        catalog.Directories.Should().Contain(directory => directory.Id == secondDirectoryId && directory.Name == "Reports");
    }

    [Test]
    public async Task List_tags_and_directories_returns_filter_identifiers_without_documents()
    {
        var filters = await tools.ListTagsAndDirectories(CancellationToken.None);

        filters.Tags.Should().HaveCount(2);
        filters.Tags.Should().Contain(tag => tag.Id == sharedTagId && tag.Name == "department");
        filters.Tags.Should().Contain(tag => tag.Id == documentTagId && tag.Name == "reviewed");
        filters.Directories.Should().HaveCount(2);
        filters.Directories.Should().Contain(directory => directory.Id == firstDirectoryId && directory.Name == "Contracts");
        filters.Directories.Should().Contain(directory => directory.Id == secondDirectoryId && directory.Name == "Reports");
    }

    [Test]
    public async Task Search_applies_directory_and_all_tag_filters_and_reports_legacy_line_coordinates()
    {
        var results = await tools.SearchDocuments(
            "invo",
            [firstDirectoryId, secondDirectoryId],
            [sharedTagId, documentTagId],
            "and");

        results.Should().ContainSingle();
        results[0].DocumentId.Should().Be(firstDocumentId);
        results[0].DirectoryId.Should().Be(firstDirectoryId);
        results[0].Page.Should().Be(2);
        results[0].Line.Should().BeNull();
        results[0].LineText.Should().BeNull();
        results[0].LineTextUnavailableReason.Should().Contain("before line coordinates");
        await documentService.DidNotReceive().OpenPdfAsync(Arg.Any<Guid>());
    }

    [Test]
    public async Task Search_rejects_queries_containing_multiple_words()
    {
        var search = () => tools.SearchDocuments("invoice report", cancellationToken: CancellationToken.None);

        await search.Should().ThrowAsync<ArgumentException>()
                     .WithMessage("query must be a single word or word fragment without whitespace. (Parameter 'query')");
    }

    [Test]
    public async Task Search_or_tag_mode_includes_a_match_with_either_document_or_directory_tag()
    {
        var results = await tools.SearchDocuments("invoice", tagIds: [documentTagId, sharedTagId], tagMode: "or");

        results.Select(hit => hit.DocumentId).Should().BeEquivalentTo([firstDocumentId, secondDocumentId]);
        results.Single(hit => hit.DocumentId == secondDocumentId).LineTextUnavailableReason.Should().Contain("unavailable");
        await documentService.Received(1).OpenPdfAsync(secondDocumentId);
    }

    [Test]
    public async Task Excerpt_rejects_non_one_based_coordinates_and_context_over_the_limit()
    {
        var service = new DocumentExcerptService(documentService);

        var invalidPosition = await service.ReadAsync(firstDocumentId, 0, 1);
        var excessiveContext = await service.ReadAsync(firstDocumentId, 1, 1, before: 21);

        invalidPosition.Found.Should().BeFalse();
        invalidPosition.Message.Should().Contain("one-based");
        excessiveContext.Found.Should().BeFalse();
        excessiveContext.Message.Should().Contain("between 0 and 20");
        await documentService.DidNotReceive().OpenPdfAsync(Arg.Any<Guid>());
    }

    [Test]
    public void Line_navigation_returns_context_across_page_boundaries()
    {
        var pages = new Dictionary<int, string[]>
        {
            [1] = ["one", "two"],
            [2] = ["three", "four"]
        };

        var group = LineNavigation.GetGroup(2, page => pages[page], new LinePosition(1, 2), 1, 1);

        group.Lines.Should().Equal(new LinePosition(1, 1), new LinePosition(1, 2), new LinePosition(2, 1));
        group.Before.Should().BeNull();
        group.After.Should().Be(new LinePosition(2, 2));
    }
}