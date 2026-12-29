using System.Security.Cryptography;
using System.Text;
using BookHeaven.EbookManager.Enums;

namespace BookHeaven.EbookManager.Helpers;

/// <summary>
/// Fingerprints the source code of a reader, embedded in the assembly by the project file,
/// so anything cached from its output can be discarded when (and only when) that code changes.
/// </summary>
internal static class ReaderSourceVersion
{
    internal const string SharedResourcePrefix = "ReaderSources/Shared/";

    public static string Compute(Format format)
    {
        var assembly = typeof(ReaderSourceVersion).Assembly;
        var prefix = GetResourcePrefix(format);
        return Hash(assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) ||
                           name.StartsWith(SharedResourcePrefix, StringComparison.Ordinal))
            .Select(name =>
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                return (name, reader.ReadToEnd());
            }));
    }

    internal static string GetResourcePrefix(Format format) =>
        $"ReaderSources/{(format == Format.Cb7 ? Format.Cbz : format)}/";

    internal static string Hash(IEnumerable<(string Name, string Source)> sources)
    {
        // Line endings depend on how the repository was checked out, not on the code.
        var content = string.Concat(sources
            .OrderBy(source => source.Name, StringComparer.Ordinal)
            .Select(source => $"{source.Name}\0{source.Source.ReplaceLineEndings("\n")}\0"));

        if (content.Length == 0) throw new InvalidOperationException("No reader sources are embedded in the assembly.");

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..16];
    }
}
