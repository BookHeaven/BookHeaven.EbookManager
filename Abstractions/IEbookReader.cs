using BookHeaven.EbookManager.Entities;

namespace BookHeaven.EbookManager.Abstractions;

public interface IEbookReader
{
    /// <summary>Changes whenever the code that produces this reader's output does.</summary>
    string Version { get; }

    Task<Ebook> ReadMetadataAsync(string path);
    Task<Ebook> ReadAllAsync(string path);
}