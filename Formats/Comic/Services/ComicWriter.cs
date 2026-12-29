using BookHeaven.EbookManager.Abstractions;
using BookHeaven.EbookManager.Entities;
using BookHeaven.EbookManager.Formats.Comic.XML;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.SevenZip;
using SharpCompress.Writers.Zip;

namespace BookHeaven.EbookManager.Formats.Comic.Services;

/// <summary>
/// Stores the metadata of comic book archives (CBZ and CB7) in their ComicInfo.xml, creating it when missing.
/// </summary>
public class ComicWriter : IEbookWriter
{
    public Task ReplaceMetadataAsync(string bookPath, Ebook ebook) => Task.Run(() =>
    {
        // The archive is rebuilt aside so a failure can't corrupt the original.
        var temporaryPath = $"{bookPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            RebuildArchive(bookPath, temporaryPath, ebook);
            File.Move(temporaryPath, bookPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    });

    // The cover of a comic is its first page, which must not be overwritten.
    public Task ReplaceCoverAsync(string bookPath, string newCoverPath) => Task.CompletedTask;

    private static void RebuildArchive(string sourcePath, string destinationPath, Ebook ebook)
    {
        using var source = ArchiveFactory.OpenArchive(sourcePath);
        var comicInfoKey = ComicReader.FindComicInfo(source)?.Key;
        string? existingXml = null;

        using var destination = File.Create(destinationPath);
        using var writer = sourcePath.EndsWith(".cb7", StringComparison.OrdinalIgnoreCase)
            ? WriterFactory.OpenWriter(destination, ArchiveType.SevenZip, new SevenZipWriterOptions())
            : WriterFactory.OpenWriter(destination, ArchiveType.Zip, new ZipWriterOptions(CompressionType.Deflate));

        void CopyEntry(IEntry entry, Func<Stream> openStream)
        {
            if (entry.IsDirectory || entry.Key is null) return;

            using var stream = openStream();
            if (entry.Key == comicInfoKey)
            {
                using var textReader = new StreamReader(stream);
                existingXml = textReader.ReadToEnd();
            }
            else
            {
                writer.Write(entry.Key, stream, entry.LastModifiedTime);
            }
        }

        // Solid archives are only efficient when read sequentially.
        if (source.IsSolid)
        {
            using var entries = source.ExtractAllEntries();
            while (entries.MoveToNextEntry())
            {
                CopyEntry(entries.Entry, entries.OpenEntryStream);
            }
        }
        else
        {
            foreach (var entry in source.Entries)
            {
                CopyEntry(entry, entry.OpenEntryStream);
            }
        }

        using var comicInfo = new MemoryStream(ComicInfo.Write(ebook, existingXml));
        writer.Write(comicInfoKey ?? ComicReader.ComicInfoFileName, comicInfo, DateTime.Now);
    }
}
