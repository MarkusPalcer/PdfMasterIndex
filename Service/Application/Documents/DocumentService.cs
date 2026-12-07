using AutoInterfaceAttributes;
using Microsoft.EntityFrameworkCore;
using PdfMasterIndex.Service.Attributes;
using PdfMasterIndex.Service.Infrastructure.Persistence;
using SimpleDateTimeProvider;
using UglyToad.PdfPig;

namespace PdfMasterIndex.Service.Application.Documents;

[AutoInterface]
[Lifetime(ServiceLifetime.Singleton)]
public class DocumentService : IDocumentService, IDisposable
{
    private readonly IServiceScopeFactory scopeFactory;
    private readonly IDocumentFileReader fileReader;
    private readonly DocumentCache cache;
    private readonly SemaphoreSlim loadLock = new(1, 1);

    public DocumentService(IServiceScopeFactory scopeFactory, IConfiguration configuration, IDateTimeProvider clock, IDocumentFileReader fileReader)
    {
        this.scopeFactory = scopeFactory;
        this.fileReader = fileReader;
        var seconds = configuration.GetValue("DocumentCache:SlidingExpirationSeconds", 300);
        var megabytes = configuration.GetValue("DocumentCache:MaxSizeMB", 1024L);
        cache = new DocumentCache(TimeSpan.FromSeconds(seconds), checked(megabytes * 1024 * 1024), clock);
    }

    public async Task<DocumentStream?> OpenStreamAsync(Guid id)
    {
        var cached = cache.Get(id);
        if (cached != null) return CreateStream(cached);

        await loadLock.WaitAsync();
        try
        {
            cached = cache.Get(id);
            if (cached != null) return CreateStream(cached);
            cached = await LoadAsync(id);
            if (cached == null) return null;
            cache.Set(id, cached);
            return CreateStream(cached);
        }
        finally
        {
            loadLock.Release();
        }
    }

    private static DocumentStream CreateStream(CachedDocument document) =>
        new(new MemoryStream(document.Bytes, writable: false), document.Name);

    private async Task<CachedDocument?> LoadAsync(Guid id)
    {
        using var scope = scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IRepository>();
        var document = await repository.Documents.Include(x => x.ScanPath).SingleOrDefaultAsync(x => x.Id == id);
        if (document == null) return null;

        try
        {
            await using var stream = fileReader.OpenRead(Path.Combine(document.ScanPath.Path, document.FilePath));
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            return new CachedDocument(buffer.ToArray(), document.Name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public async Task<OpenedPdf?> OpenPdfAsync(Guid id)
    {
        var document = await OpenStreamAsync(id);
        if (document == null) return null;
        try
        {
            return new OpenedPdf(PdfDocument.Open(document.Stream), document.Stream);
        }
        catch
        {
            document.Stream.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        cache.Dispose();
        loadLock.Dispose();
    }
}

public record DocumentStream(Stream Stream, string Name);

public sealed class OpenedPdf(PdfDocument document, Stream stream) : IDisposable
{
    public PdfDocument Document { get; } = document;

    public void Dispose()
    {
        try { Document.Dispose(); }
        finally { stream.Dispose(); }
    }
}