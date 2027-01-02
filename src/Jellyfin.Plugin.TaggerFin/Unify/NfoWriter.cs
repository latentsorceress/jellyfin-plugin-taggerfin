using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Jellyfin.Plugin.TaggerFin.Unify;

/// <summary>
/// Puts album artists and genres into an album.nfo, leaving everything else in it as it was.
/// Jellyfin reads NFO files before the tags, so what is written here survives a metadata refresh.
/// </summary>
public static class NfoWriter
{
    public const string AlbumFileName = "album.nfo";

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>
    /// NFO files often come with downloaded music, so nothing in one may make the server open another file
    /// or address, or swell in memory: a file with a document type is refused (<see cref="XmlException"/>).
    /// </summary>
    internal static XDocument Load(TextReader text, LoadOptions options = LoadOptions.None)
    {
        using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, options);
    }

    /// <summary>
    /// The NFO text with these album artists and genres, or null if it already has them.
    /// A null list leaves that field alone. Throws <see cref="XmlException"/> on a file that is not XML.
    /// </summary>
    public static string? Update(string xml, IReadOnlyList<string>? albumArtists, IReadOnlyList<string>? genres)
    {
        using var text = new StringReader(xml);
        var doc = Load(text, LoadOptions.PreserveWhitespace);
        var root = doc.Root ?? throw new XmlException("The NFO has no root element.");
        var changed = false;
        if (albumArtists is { Count: > 0 })
        {
            changed |= Replace(root, "albumartist", albumArtists, ["artist", "title"]);
        }

        if (genres is { Count: > 0 })
        {
            changed |= Replace(root, "genre", genres, ["albumartist", "artist", "title"]);
        }

        if (!changed)
        {
            return null;
        }

        // Re-indent the whole file the way Jellyfin writes NFOs: two spaces, no BOM.
        var clean = XDocument.Parse(doc.ToString(SaveOptions.DisableFormatting));
        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", Encoding = Utf8NoBom, OmitXmlDeclaration = false };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
        {
            clean.Save(writer);
        }

        return Utf8NoBom.GetString(stream.ToArray());
    }

    private static bool Replace(XElement root, string name, IReadOnlyList<string> values, string[] after)
    {
        var existing = root.Elements(name).ToList();
        if (existing.Select(e => e.Value.Trim()).SequenceEqual(values, StringComparer.Ordinal))
        {
            return false;
        }

        // Where the new elements go: where the old ones were, else after the first of `after` found.
        XNode? anchor = existing.FirstOrDefault()?.PreviousNode;
        var atStart = existing.Count > 0 && anchor is null;
        if (existing.Count == 0)
        {
            anchor = after.Select(a => root.Elements(a).LastOrDefault()).FirstOrDefault(e => e is not null);
            atStart = anchor is null;
        }

        foreach (var e in existing)
        {
            e.Remove();
        }

        var fresh = values.Select(v => new XElement(name, v)).ToArray();
        if (atStart)
        {
            root.AddFirst(fresh);
        }
        else
        {
            anchor!.AddAfterSelf(fresh);
        }

        return true;
    }
}
