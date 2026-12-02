using System.Xml;
using System.Xml.XPath;

namespace DBNAlliance.Validation.Xml;

/// <summary>
/// Loads untrusted XML safely. DTDs are refused outright, which blocks external entity (XXE)
/// and entity expansion ("billion laughs") attacks; no external resources are ever fetched;
/// and the document size is capped.
/// </summary>
internal static class SecureXml
{
    /// <summary>Reader settings for untrusted documents.</summary>
    public static XmlReaderSettings ReaderSettings(long maxCharacters) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 0,
        MaxCharactersInDocument = maxCharacters,
        IgnoreProcessingInstructions = false,
        CloseInput = false,
    };

    /// <summary>
    /// Parses a document into a read-only, line-numbered <see cref="XPathDocument"/>.
    /// Throws <see cref="XmlException"/> for malformed or disallowed input.
    /// </summary>
    public static XPathDocument Load(ReadOnlyMemory<byte> bytes, long maxCharacters)
    {
        using var stream = new MemoryStream(bytes.ToArray(), writable: false);
        using var reader = XmlReader.Create(stream, ReaderSettings(maxCharacters));
        return new XPathDocument(reader, XmlSpace.Preserve);
    }

    /// <summary>Turns a reader error into a message a user can act on.</summary>
    public static string Describe(XmlException ex)
    {
        if (ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase))
        {
            return "Document type declarations (DTDs) are not allowed. Remove the <!DOCTYPE ...> declaration.";
        }

        if (ex.Message.Contains("MaxCharactersInDocument", StringComparison.OrdinalIgnoreCase)
            || ex.Message.Contains("exceeds", StringComparison.OrdinalIgnoreCase))
        {
            return "The document is larger than the maximum allowed size.";
        }

        // Strip the reader's own position suffix; line and column are reported separately.
        var message = ex.Message;
        var at = message.IndexOf(" Line ", StringComparison.Ordinal);
        return at > 0 ? message[..at].TrimEnd('.') + "." : message;
    }
}
