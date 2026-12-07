namespace PdfMasterIndex.Service.Domain.Index;

public class Occurrence
{
    /// <summary>
    /// The persistence-id of the occurrence.
    /// </summary>
    public Guid Id { get; set; }
    
    /// <summary>
    /// The word that is being indexed.
    /// </summary>
    public required Word Word { get; set; }
    public Guid WordId { get; set; }
    
    /// <summary>
    /// The document that contains the word.
    /// </summary>
    public required Document Document { get; set; }
    public Guid DocumentId { get; set; }
    
    /// <summary>
    /// The one-based page on which the word starts.
    /// </summary>
    public int Page { get; set; }

    /// <summary>
    /// The one-based extracted-text line on which the word starts, or null for previously indexed occurrences.
    /// </summary>
    public int? Line { get; set; }
    
    /// <summary>
    /// The zero-based position of the word on the page.
    /// </summary>
    public uint PagePosition { get; set; }
    
    /// <summary>
    /// The zero-based position of the word in the document.
    /// </summary>
    public uint DocumentPosition { get; set; }
}