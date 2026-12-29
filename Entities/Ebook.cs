using BookHeaven.EbookManager.Enums;

namespace BookHeaven.EbookManager.Entities;

public class Ebook
{
    public string FilePath { get; set; } = null!;
    public Format Format { get; set; }
    public string Title { get; set; } = null!;
    public string? Synopsis { get; set; }
    public string Author { get; set; } = null!;
    public IReadOnlyList<EbookCreator> Creators { get; set; } = [];
    public string Language { get; set; } = null!;
    public string? Series { get; set; }
    public decimal? Volume { get; set; }
    public decimal? SeriesIndex { get; set; }
    public ReadingDirection ReadingDirection { get; set; } = ReadingDirection.LeftToRight;
    public IReadOnlyList<string> Tags { get; set; } = [];
    public string? Publisher { get; set; }
    public string? PublishDate { get; set; }
    public IReadOnlyList<Identifier> Identifiers { get; set; } = [];
    public byte[]? Cover { get; set; }
    public Content Content { get; set; } = new();
    public int Pages { get; set; }
    /// <summary>The format keeps its metadata in a separate file and the book doesn't have one.</summary>
    public bool IsMissingMetadataFile { get; set; }
}

public class Identifier
{
    public string Scheme { get; set; } = null!;
    public string Value { get; set; } = null!;
}

public class Content
{
    public IReadOnlyList<TocEntry> TableOfContents { get; set; } = [];
    public IReadOnlyList<Chapter> Chapters { get; set; } = [];
    public IReadOnlyList<Stylesheet> Stylesheets { get; set; } = [];
    
    public TocEntry? GetChapterFromTableOfContents(string? itemId)
    {
        return itemId is null ? null : GetTitle(TableOfContents);

        // Search recursively for the title of the chapter with the specified item id
        TocEntry? GetTitle(IReadOnlyList<TocEntry> chapters)
        {
            foreach (var chapter in chapters)
            {
                if (chapter.Id == itemId)
                    return chapter;
                var title = GetTitle(chapter.Entries);
                if (title != null)
                    return title;
            }
            return null;
        }
    }
    
}

public class TocEntry
{
    public string? Id { get; set; }
    public string? Title { get; set; }

    /// <summary>
    /// 1-based page index within the chapter. Only set when the chapter holds
    /// several discrete pages (like comic pages) instead of continuous content.
    /// </summary>
    public int? Page { get; set; }

    public IReadOnlyList<TocEntry> Entries { get; set; } = [];
    
    public bool ContainsEntry(string? itemId)
    {
        return itemId is not null && Contains(Entries);

        bool Contains(IReadOnlyList<TocEntry> chapters)
        {
            return chapters.Any(chapter => chapter.Id == itemId || Contains(chapter.Entries));
        }
    }
}

public class Chapter
{
    public string Identifier { get; set; } = null!;
    public string? Title { get; set; }
    public string Content { get; set; } = string.Empty;
    public IReadOnlyList<string> Stylesheets { get; set; } = [];
    public string? ParagraphClassName { get; set; }
}

public class Stylesheet
{
    public string Identifier { get; set; } = null!;
    public string Content { get; set; } = null!;
}