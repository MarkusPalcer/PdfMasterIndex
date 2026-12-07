using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using PdfMasterIndex.Service.Application.Documents;
using PdfMasterIndex.Service.Domain.Index;
using PdfMasterIndex.Service.Infrastructure.Persistence;
using SimpleDateTimeProvider;

namespace PdfMasterIndex.Service.Tests;

[TestFixture]
public class DocumentServiceTests
{
    private ServiceProvider services = null!;
    private IDocumentFileReader reader = null!;
    private DocumentService service = null!;
    private IDateTimeProvider clock = null!;
    private DateTime now;
    private readonly string root = Path.Combine("test", "documents");

    [SetUp]
    public void SetUp()
    {
        var registrations = new ServiceCollection();
        var databaseName = Guid.NewGuid().ToString();
        registrations.AddLogging();
        registrations.AddDbContext<MasterIndexDbContext>(options =>
            options.UseInMemoryDatabase(databaseName));
        registrations.AddScoped<IRepository, Repository>();
        services = registrations.BuildServiceProvider();
        reader = Substitute.For<IDocumentFileReader>();
        now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(_ => now);
        service = CreateService();
    }

    [TearDown]
    public void TearDown()
    {
        service.Dispose();
        services.Dispose();
    }

    [Test]
    public async Task Cached_document_returns_independent_streams_and_reads_file_once()
    {
        var id = await AddDocument("first.pdf");
        var bytes = new byte[] { 1, 2, 3 };
        reader.OpenRead(Path.Combine(root, "first.pdf")).Returns(_ => new MemoryStream(bytes));

        var first = await service.OpenStreamAsync(id);
        var second = await service.OpenStreamAsync(id);

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        first!.Name.Should().Be("first.pdf");
        second!.Name.Should().Be("first.pdf");
        first.Stream.Should().NotBeSameAs(second.Stream);
        first.Stream.ReadByte().Should().Be(1);
        second.Stream.Position.Should().Be(0);
        first.Stream.Dispose();
        second.Stream.ReadByte().Should().Be(1);
        second.Stream.Dispose();
        reader.Received(1).OpenRead(Path.Combine(root, "first.pdf"));
    }

    [Test]
    public async Task Missing_document_returns_null_without_opening_a_file()
    {
        (await service.OpenStreamAsync(Guid.NewGuid())).Should().BeNull();
        (await service.OpenPdfAsync(Guid.NewGuid())).Should().BeNull();
        reader.DidNotReceive().OpenRead(Arg.Any<string>());
    }

    [Test]
    public async Task Invalid_pdf_throws_without_disposing_cached_data()
    {
        var id = await AddDocument("invalid.pdf");
        var path = Path.Combine(root, "invalid.pdf");
        reader.OpenRead(path).Returns(_ => new MemoryStream(new byte[] { 42 }));

        Func<Task> open = async () => await service.OpenPdfAsync(id);
        await open.Should().ThrowAsync<Exception>();
        await ReadAndDispose(id);
        reader.Received(1).OpenRead(path);
    }

    [TestCase(typeof(FileNotFoundException))]
    [TestCase(typeof(DirectoryNotFoundException))]
    public async Task Missing_file_returns_null_and_can_be_retried(Type exceptionType)
    {
        var id = await AddDocument("missing.pdf");
        var path = Path.Combine(root, "missing.pdf");
        var exists = false;
        reader.OpenRead(path).Returns(_ => exists
            ? new MemoryStream(new byte[] { 42 })
            : throw (Exception)Activator.CreateInstance(exceptionType)!);

        (await service.OpenStreamAsync(id)).Should().BeNull();
        exists = true;
        var result = await service.OpenStreamAsync(id);

        result.Should().NotBeNull();
        result!.Stream.ReadByte().Should().Be(42);
        result.Stream.Dispose();
        reader.Received(2).OpenRead(path);
    }

    [Test]
    public async Task Cached_document_expires_at_the_sliding_expiration_boundary()
    {
        var id = await AddDocument("expires.pdf");
        var path = Path.Combine(root, "expires.pdf");
        reader.OpenRead(path).Returns(_ => new MemoryStream(new byte[] { 42 }));

        await ReadAndDispose(id);
        now = now.AddSeconds(300);
        await ReadAndDispose(id);

        reader.Received(2).OpenRead(path);
    }

    [Test]
    public async Task Cache_hit_extends_sliding_expiration()
    {
        var id = await AddDocument("sliding.pdf");
        var path = Path.Combine(root, "sliding.pdf");
        reader.OpenRead(path).Returns(_ => new MemoryStream(new byte[] { 42 }));

        await ReadAndDispose(id);
        now = now.AddSeconds(299);
        await ReadAndDispose(id);
        now = now.AddSeconds(299);
        await ReadAndDispose(id);
        reader.Received(1).OpenRead(path);
        now = now.AddSeconds(300);
        await ReadAndDispose(id);
        reader.Received(2).OpenRead(path);
    }

    [Test]
    public async Task Least_recently_used_document_is_evicted_when_capacity_is_exceeded()
    {
        var first = await AddDocument("first.pdf");
        var second = await AddDocument("second.pdf");
        var third = await AddDocument("third.pdf");
        reader.OpenRead(Arg.Any<string>()).Returns(_ => new MemoryStream(new byte[512 * 1024]));

        await ReadAndDispose(first);
        await ReadAndDispose(second);
        await ReadAndDispose(first);
        await ReadAndDispose(third);
        await ReadAndDispose(first);
        await ReadAndDispose(second);

        reader.Received(1).OpenRead(Path.Combine(root, "first.pdf"));
        reader.Received(2).OpenRead(Path.Combine(root, "second.pdf"));
        reader.Received(1).OpenRead(Path.Combine(root, "third.pdf"));
    }

    [Test]
    public async Task Concurrent_requests_share_one_load_but_receive_separate_streams()
    {
        var id = await AddDocument("concurrent.pdf");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.OpenRead(Arg.Any<string>()).Returns(_ => new BlockingStream(entered, release));

        var first = service.OpenStreamAsync(id);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var requests = Enumerable.Range(0, 15).Select(_ => service.OpenStreamAsync(id)).Prepend(first).ToArray();
            release.TrySetResult();
            var results = await Task.WhenAll(requests).WaitAsync(TimeSpan.FromSeconds(10));

            results.Should().OnlyContain(result => result != null && result.Name == "concurrent.pdf");
            results.Select(result => result!.Stream).Distinct().Should().HaveCount(requests.Length);
            foreach (var result in results)
            {
                result!.Stream.ReadByte().Should().Be(42);
                result.Stream.Dispose();
            }
            reader.Received(1).OpenRead(Path.Combine(root, "concurrent.pdf"));
        }
        finally
        {
            release.TrySetResult();
            await first;
        }
    }

    private DocumentService CreateService()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DocumentCache:SlidingExpirationSeconds"] = "300",
            ["DocumentCache:MaxSizeMB"] = "1"
        }).Build();
        return new DocumentService(services.GetRequiredService<IServiceScopeFactory>(), configuration, clock, reader);
    }

    private async Task<Guid> AddDocument(string fileName)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MasterIndexDbContext>();
        var document = new Document
        {
            Id = Guid.NewGuid(), Name = fileName, FilePath = fileName, Hash = "hash",
            ScanPath = new ScanPath { Id = Guid.NewGuid(), Name = "test", Path = root }
        };
        context.Documents.Add(document);
        await context.SaveChangesAsync();
        return document.Id;
    }

    private async Task ReadAndDispose(Guid id)
    {
        var result = await service.OpenStreamAsync(id);
        result.Should().NotBeNull();
        result!.Stream.Dispose();
    }

    private sealed class BlockingStream(TaskCompletionSource entered, TaskCompletionSource release)
        : MemoryStream(new byte[] { 42 })
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            await base.CopyToAsync(destination, bufferSize, cancellationToken);
        }
    }
}