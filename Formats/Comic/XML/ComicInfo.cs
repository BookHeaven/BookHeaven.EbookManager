using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BookHeaven.EbookManager.Entities;
using BookHeaven.EbookManager.Enums;
using BookHeaven.EbookManager.Formats.Comic.Services;

namespace BookHeaven.EbookManager.Formats.Comic.XML;

/// <summary>
/// Model for the ComicInfo.xml metadata sidecar used by comic archives.
/// See https://anansi-project.github.io/docs/comicinfo for the schema.
/// Parsing is namespace-agnostic and tolerant of malformed or unexpected files.
/// </summary>
public sealed class ComicInfo
{
    private static readonly Dictionary<string, string> CreatorRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["writer"] = "Writer",
        ["penciller"] = "Penciller",
        ["inker"] = "Inker",
        ["colorist"] = "Colorist",
        ["letterer"] = "Letterer",
        ["coverartist"] = "CoverArtist",
        ["editor"] = "Editor",
        ["translator"] = "Translator"
    };

    private static readonly string[] TagFields = ["genre", "characters", "teams", "storyarc"];

    public string? Title { get; private set; }
    public string? Series { get; private set; }
    public decimal? Number { get; private set; }
    public decimal? Volume { get; private set; }
    public string? Summary { get; private set; }
    public string? Publisher { get; private set; }
    public string? LanguageIso { get; private set; }
    public int? Year { get; private set; }
    public int? Month { get; private set; }
    public int? Day { get; private set; }
    public string? Manga { get; private set; }
    public IReadOnlyList<EbookCreator> Creators { get; private set; } = [];
    public IReadOnlyList<string> Tags { get; private set; } = [];

    public static ComicInfo? Parse(string xml)
    {
        var document = LoadDocument(xml);
        if (document is null) return null;

        var comicInfo = new ComicInfo();
        var creators = new List<EbookCreator>();
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var element in document.Root?.Elements() ?? [])
        {
            var value = element.Value.Trim();
            if (value.Length == 0) continue;

            var fieldName = element.Name.LocalName.ToLowerInvariant();
            switch (fieldName)
            {
                case "title":
                    comicInfo.Title ??= value;
                    break;
                case "series":
                    comicInfo.Series ??= value;
                    break;
                case "number":
                    comicInfo.Number ??= ParseDecimal(value);
                    break;
                case "volume":
                    comicInfo.Volume ??= ParseDecimal(value);
                    break;
                case "summary":
                    comicInfo.Summary ??= value;
                    break;
                case "publisher":
                    comicInfo.Publisher ??= value;
                    break;
                case "languageiso":
                    comicInfo.LanguageIso ??= value;
                    break;
                case "year":
                    comicInfo.Year ??= ParseInt(value);
                    break;
                case "month":
                    comicInfo.Month ??= ParseInt(value);
                    break;
                case "day":
                    comicInfo.Day ??= ParseInt(value);
                    break;
                case "manga":
                    comicInfo.Manga ??= value;
                    break;
                default:
                    if (CreatorRoles.TryGetValue(fieldName, out var role))
                    {
                        creators.AddRange(SplitMultipleValues(value).Select(name => new EbookCreator { Name = name, Role = role }));
                    }
                    else if (TagFields.Contains(fieldName))
                    {
                        foreach (var tag in SplitMultipleValues(value))
                        {
                            tags.Add(tag);
                        }
                    }
                    break;
            }
        }

        comicInfo.Creators = creators;
        comicInfo.Tags = [.. tags];
        return comicInfo;
    }

    /// <summary>
    /// Merges the metadata of <paramref name="ebook"/> into an existing ComicInfo.xml,
    /// keeping the fields BookHeaven doesn't manage. A missing or malformed file is replaced.
    /// </summary>
    internal static byte[] Write(Ebook ebook, string? existingXml)
    {
        var document = (existingXml is null ? null : LoadDocument(existingXml))
                       ?? new XDocument(new XElement("ComicInfo"));
        var root = document.Root!;

        SetValue(root, "Title", ebook.Title);
        SetValue(root, "Series", ebook.Series);
        SetValue(root, "Number", ebook.SeriesIndex?.ToString("0.##", CultureInfo.InvariantCulture));
        SetValue(root, "Volume", ebook.Volume?.ToString("0.##", CultureInfo.InvariantCulture));
        SetValue(root, "Summary", ebook.Synopsis);
        SetValue(root, "Publisher", ebook.Publisher);
        SetValue(root, "LanguageISO", ebook.Language);
        WritePublishDate(root, ebook.PublishDate);
        WriteReadingDirection(root, ebook.ReadingDirection);
        WriteCreators(root, ebook);
        WriteTags(root, ebook.Tags);

        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    private static XDocument? LoadDocument(string xml)
    {
        try
        {
            return XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static List<XElement> FindElements(XElement root, string name) =>
    [
        .. root.Elements().Where(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
    ];

    private static void SetValue(XElement root, string name, string? value)
    {
        var elements = FindElements(root, name);
        if (string.IsNullOrWhiteSpace(value))
        {
            elements.ForEach(element => element.Remove());
            return;
        }

        if (elements.Count == 0)
        {
            root.Add(new XElement(root.Name.Namespace + name, value));
            return;
        }

        elements[0].Value = value;
        elements.Skip(1).ToList().ForEach(element => element.Remove());
    }

    private static void WritePublishDate(XElement root, string? publishDate)
    {
        // Partial dates aren't always imported, so an absent date keeps whatever the file says.
        if (string.IsNullOrWhiteSpace(publishDate)) return;

        var parts = publishDate.Split('T')[0].Split('-');
        string[] fields = ["Year", "Month", "Day"];
        for (var index = 0; index < fields.Length; index++)
        {
            var part = index < parts.Length ? ParseInt(parts[index]) : null;
            SetValue(root, fields[index], part?.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void WriteReadingDirection(XElement root, ReadingDirection readingDirection)
    {
        const string rightToLeft = "YesAndRightToLeft";
        if (readingDirection == ReadingDirection.RightToLeft)
        {
            SetValue(root, "Manga", rightToLeft);
        }
        else if (FindElements(root, "Manga").Any(element => element.Value.Trim().Equals(rightToLeft, StringComparison.OrdinalIgnoreCase)))
        {
            SetValue(root, "Manga", "Yes");
        }
    }

    private static void WriteCreators(XElement root, Ebook ebook)
    {
        const string writerRole = "Writer";
        var creators = ebook.Creators
            .Select(creator => (Name: creator.Name.Trim(), Role: string.IsNullOrWhiteSpace(creator.Role) ? writerRole : creator.Role))
            .ToList();

        var author = ebook.Author?.Trim();
        if (!string.IsNullOrEmpty(author) && author != ComicReader.UnknownAuthor && creators.All(creator => creator.Name != author))
        {
            creators.Add((author, writerRole));
        }

        foreach (var role in CreatorRoles.Values)
        {
            var names = creators
                .Where(creator => creator.Role.Equals(role, StringComparison.OrdinalIgnoreCase))
                .Select(creator => creator.Name)
                .OrderByDescending(name => name == author)
                .Distinct();
            SetValue(root, role, string.Join(", ", names));
        }
    }

    private static void WriteTags(XElement root, IReadOnlyList<string> tags)
    {
        var remaining = new List<string>(tags.Distinct(StringComparer.OrdinalIgnoreCase));
        string[] specificFields = ["Characters", "Teams", "StoryArc"];
        foreach (var field in specificFields)
        {
            var kept = FindElements(root, field)
                .SelectMany(element => SplitMultipleValues(element.Value))
                .Where(value => tags.Contains(value, StringComparer.OrdinalIgnoreCase))
                .ToList();
            SetValue(root, field, string.Join(", ", kept));
            remaining.RemoveAll(tag => kept.Contains(tag, StringComparer.OrdinalIgnoreCase));
        }

        SetValue(root, "Genre", string.Join(", ", remaining));
    }

    private static decimal? ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static IEnumerable<string> SplitMultipleValues(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}