using AutoInterfaceAttributes;

namespace PdfMasterIndex.Service.Application.Documents;

[AutoInterface]
public class DocumentFileReader : IDocumentFileReader
{
    public Stream OpenRead(string path) => File.OpenRead(path);
}