using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using BookHeaven.EbookManager.Entities;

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
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            return null;
        }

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

    private static decimal? ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static int? ParseInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : null;

    private static IEnumerable<string> SplitMultipleValues(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}