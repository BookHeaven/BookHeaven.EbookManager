using System.Text;
using BookHeaven.EbookManager.Abstractions;
using BookHeaven.EbookManager.Entities;
using BookHeaven.EbookManager.Enums;
using BookHeaven.EbookManager.Formats.Comic.XML;
using BookHeaven.EbookManager.Helpers;
using Microsoft.Extensions.Options;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace BookHeaven.EbookManager.Formats.Comic.Services;

/// <summary>
/// Reads comic book archives (CBZ and CB7). All pages are loaded into a single
/// chapter so the reader can paginate them like a continuous book, and the images
/// are extracted to the cache folder so the reader can serve them like EPUB images.
/// The table of contents points to each page via its <see cref="TocEntry.Page"/> index.
/// Metadata comes from the ComicInfo.xml sidecar when present.
/// </summary>
public class ComicReader(IOptions<EbookManagerOptions> options) : IEbookReader
{
    internal const string ComicInfoFileName = "ComicInfo.xml";
    internal const string UnknownAuthor = "Unknown";

    private static readonly HashSet<string> SupportedImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp" };

    private static readonly string SourceVersion = ReaderSourceVersion.Compute(Format.Cbz);

    public string Version => SourceVersion;

    public Task<Ebook> ReadMetadataAsync(string path) => ReadAsync(path, metadataOnly: true);

    public Task<Ebook> ReadAllAsync(string path) => ReadAsync(path, metadataOnly: false);

    private async Task<Ebook> ReadAsync(string path, bool metadataOnly)
    {
        var format = path.EndsWith(".cb7", StringComparison.OrdinalIgnoreCase) ? Format.Cb7 : Format.Cbz;

        using var archive = ArchiveFactory.OpenArchive(path);
        var pageEntries = GetPageEntries(archive);
        var comicInfoEntry = FindComicInfo(archive);
        var comicInfo = LoadComicInfo(comicInfoEntry);

        var ebook = BuildMetadata(path, format, pageEntries.Count, comicInfo);
        ebook.IsMissingMetadataFile = comicInfoEntry is null;
        ebook.Cover = await ReadEntryBytesAsync(pageEntries.FirstOrDefault());

        if (!metadataOnly)
        {
            ebook.Content = await LoadPagesAsync(path, pageEntries);
        }

        return ebook;
    }

    private static List<IArchiveEntry> GetPageEntries(IArchive archive) =>
    [
        .. archive.Entries
            .Where(entry => !entry.IsDirectory && IsSupportedPage(entry.Key))
            .OrderBy(entry => entry.Key ?? string.Empty, NaturalStringComparer.Instance)
    ];

    private static bool IsSupportedPage(string? entryKey)
    {
        if (string.IsNullOrEmpty(entryKey)) return false;
        if (!SupportedImageExtensions.Contains(Path.GetExtension(entryKey))) return false;

        var fileName = Path.GetFileName(entryKey);
        // Skip macOS resource forks and thumbnail databases found in messy archives
        return !fileName.StartsWith("._", StringComparison.Ordinal)
               && !fileName.Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)
               && !fileName.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
               && !entryKey.Contains("__MACOSX/", StringComparison.OrdinalIgnoreCase);
    }

    internal static IArchiveEntry? FindComicInfo(IArchive archive) =>
        archive.Entries.FirstOrDefault(e => !e.IsDirectory && IsComicInfoPath(e.Key, rootOnly: true))
        ?? archive.Entries.FirstOrDefault(e => !e.IsDirectory && IsComicInfoPath(e.Key, rootOnly: false));

    private static ComicInfo? LoadComicInfo(IArchiveEntry? entry)
    {
        if (entry is null) return null;

        using var stream = entry.OpenEntryStream();
        using var reader = new StreamReader(stream);
        return ComicInfo.Parse(reader.ReadToEnd());
    }

    private Ebook BuildMetadata(string path, Format format, int pageCount, ComicInfo? comicInfo)
    {
        var fileName = Path.GetFileNameWithoutExtension(path);
        return new Ebook
        {
            FilePath = path,
            Format = format,
            Title = FirstNonEmpty(comicInfo?.Title, fileName),
            Synopsis = comicInfo?.Summary,
            Author = ResolvePrimaryAuthor(comicInfo),
            Creators = comicInfo?.Creators ?? [],
            Language = comicInfo?.LanguageIso ?? string.Empty,
            Series = comicInfo?.Series,
            Volume = comicInfo?.Volume,
            SeriesIndex = comicInfo?.Number,
            ReadingDirection = comicInfo?.Manga?.Equals("YesAndRightToLeft", StringComparison.OrdinalIgnoreCase) == true
                ? ReadingDirection.RightToLeft
                : ReadingDirection.LeftToRight,
            Tags = comicInfo?.Tags ?? [],
            Publisher = comicInfo?.Publisher,
            PublishDate = FormatPublishDate(comicInfo),
            Pages = pageCount
        };
    }

    private static string ResolvePrimaryAuthor(ComicInfo? comicInfo)
    {
        var creators = comicInfo?.Creators;
        if (creators is null or { Count: 0 }) return UnknownAuthor;

        var writer = creators.FirstOrDefault(creator => creator.Role == "Writer");
        return (writer ?? creators[0]).Name;
    }

    private static string? FormatPublishDate(ComicInfo? comicInfo)
    {
        if (comicInfo?.Year is not { } year) return null;

        return comicInfo.Month is { } month
            ? comicInfo.Day is { } day
                ? new DateOnly(year, month, day).ToString("yyyy-MM-dd")
                : $"{year:D4}-{month:D2}"
            : $"{year:D4}";
    }

    private static bool IsComicInfoPath(string? entryKey, bool rootOnly) =>
        !string.IsNullOrEmpty(entryKey)
        && Path.GetFileName(entryKey).Equals(ComicInfoFileName, StringComparison.OrdinalIgnoreCase)
        && (!rootOnly || !entryKey.Contains('/', StringComparison.Ordinal));

    private static string FirstNonEmpty(string? first, string second) =>
        !string.IsNullOrWhiteSpace(first) ? first : second;

    private async Task<Content> LoadPagesAsync(string path, List<IArchiveEntry> pageEntries)
    {
        var cacheFolder = Path.GetFileNameWithoutExtension(path);
        var cacheDirectory = Path.Combine(options.Value.CachePath, cacheFolder);
        Directory.CreateDirectory(cacheDirectory);

        var chapterId = Path.GetFileNameWithoutExtension(path);
        var tableOfContents = new List<TocEntry>();
        var chapterContent = new StringBuilder();

        for (var index = 0; index < pageEntries.Count; index++)
        {
            var entry = pageEntries[index];
            var pageNumber = index + 1;
            var title = pageNumber == 1 ? "Cover" : $"Page {pageNumber - 1}";
            var cachedFileName = $"{pageNumber:D4}_{SanitizeFileName(Path.GetFileName(entry.Key) ?? $"page{pageNumber}")}";
            var destinationPath = Path.Combine(cacheDirectory, cachedFileName);

            if (!File.Exists(destinationPath))
            {
                await using var entryStream = entry.OpenEntryStream();
                await using var fileStream = File.Create(destinationPath);
                await entryStream.CopyToAsync(fileStream);
            }

            // File names may contain characters with special meaning in URLs
            // (like '#' or spaces), so they must be escaped to avoid broken requests.
            var url = $"/cache/{Uri.EscapeDataString(cacheFolder)}/{Uri.EscapeDataString(cachedFileName)}";
            // All entries point to the single chapter; the page index locates each one.
            tableOfContents.Add(new TocEntry { Id = chapterId, Title = title, Page = pageNumber });
            chapterContent.Append(
                $"<div class=\"comic-page\" data-page=\"{pageNumber}\">" +
                $"<img src=\"{url}\" class=\"zoomable\" alt=\"{title}\" loading=\"lazy\" " +
                $"style=\"max-width:100%;max-height:100%;\" /></div>");
        }

        var chapter = new Chapter
        {
            Identifier = chapterId,
            Title = chapterId,
            Content = chapterContent.ToString()
        };

        return new Content { TableOfContents = tableOfContents, Chapters = [chapter] };
    }

    private static string SanitizeFileName(string fileName)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return new string(fileName.Select(character => invalidChars.Contains(character) ? '_' : character).ToArray());
    }

    private static async Task<byte[]> ReadEntryBytesAsync(IArchiveEntry? entry)
    {
        if (entry is null) return [];

        await using var stream = entry.OpenEntryStream();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }
}

/// <summary>
/// Orders file names the way a human expects: "page2.jpg" comes before "page10.jpg".
/// </summary>
file sealed class NaturalStringComparer : IComparer<string?>
{
    internal static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (x == y) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var xIndex = 0;
        var yIndex = 0;
        while (xIndex < x.Length && yIndex < y.Length)
        {
            var xIsDigit = char.IsDigit(x[xIndex]);
            var yIsDigit = char.IsDigit(y[yIndex]);

            if (xIsDigit && yIsDigit)
            {
                var xNumberEnd = xIndex;
                while (xNumberEnd < x.Length && char.IsDigit(x[xNumberEnd])) xNumberEnd++;
                var yNumberEnd = yIndex;
                while (yNumberEnd < y.Length && char.IsDigit(y[yNumberEnd])) yNumberEnd++;

                var xNumber = x[xIndex..xNumberEnd].TrimStart('0');
                var yNumber = y[yIndex..yNumberEnd].TrimStart('0');
                var lengthComparison = xNumber.Length.CompareTo(yNumber.Length);
                if (lengthComparison != 0) return lengthComparison;

                var digitComparison = string.CompareOrdinal(xNumber, yNumber);
                if (digitComparison != 0) return digitComparison;

                xIndex = xNumberEnd;
                yIndex = yNumberEnd;
            }
            else
            {
                var characterComparison = char.ToUpperInvariant(x[xIndex]).CompareTo(char.ToUpperInvariant(y[yIndex]));
                if (characterComparison != 0) return characterComparison;
                xIndex++;
                yIndex++;
            }
        }

        return (x.Length - xIndex).CompareTo(y.Length - yIndex);
    }
}