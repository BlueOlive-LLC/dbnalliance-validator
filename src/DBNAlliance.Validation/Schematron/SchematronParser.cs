using System.Xml;
using System.Xml.Linq;

namespace DBNAlliance.Validation.Schematron;

/// <summary>Thrown when a Schematron file cannot be loaded or uses a construct this engine does not support.</summary>
public sealed class SchematronLoadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Parses ISO Schematron. Unsupported constructs are rejected at load time rather than ignored,
/// so a rule set either runs completely or not at all.
/// </summary>
internal static class SchematronParser
{
    public static readonly XNamespace Sch = "http://purl.oclc.org/dsdl/schematron";

    private static readonly HashSet<string> SupportedQueryBindings =
        new(StringComparer.OrdinalIgnoreCase) { "xslt", "xslt2", "xpath", "xpath2" };

    // Constructs we refuse rather than silently skip.
    private static readonly HashSet<string> UnsupportedElements =
        new(StringComparer.Ordinal) { "let", "include", "extends", "phase", "param" };

    public static SchematronSchema Parse(Stream stream, string sourceName)
    {
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
            });
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new SchematronLoadException($"{sourceName}: not well-formed XML ({ex.Message})", ex);
        }

        var root = document.Root;
        if (root is null || root.Name != Sch + "schema")
        {
            throw new SchematronLoadException($"{sourceName}: root element must be sch:schema in the ISO Schematron namespace.");
        }

        var queryBinding = (string?)root.Attribute("queryBinding") ?? "xslt";
        if (!SupportedQueryBindings.Contains(queryBinding))
        {
            throw new SchematronLoadException($"{sourceName}: queryBinding '{queryBinding}' is not supported.");
        }

        var unsupported = root.Descendants()
            .Where(e => e.Name.Namespace == Sch && UnsupportedElements.Contains(e.Name.LocalName))
            .Select(e => "sch:" + e.Name.LocalName)
            .Distinct()
            .ToList();
        if (unsupported.Count > 0)
        {
            throw new SchematronLoadException($"{sourceName}: unsupported Schematron constructs: {string.Join(", ", unsupported)}.");
        }

        if (root.Descendants().Any(e => e.Name.Namespace == Sch && (string?)e.Attribute("abstract") == "true"))
        {
            throw new SchematronLoadException($"{sourceName}: abstract patterns and rules are not supported.");
        }

        var namespaces = new List<KeyValuePair<string, string>>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var ns in root.Elements(Sch + "ns"))
        {
            var prefix = Required(ns, "prefix", sourceName);
            var uri = Required(ns, "uri", sourceName);
            if (seen.TryGetValue(prefix, out var existing))
            {
                // DBNAlliance files declare some prefixes twice with the same URI; that is harmless.
                if (existing != uri)
                {
                    throw new SchematronLoadException($"{sourceName}: prefix '{prefix}' is declared with two different namespaces.");
                }

                continue;
            }

            seen[prefix] = uri;
            namespaces.Add(new(prefix, uri));
        }

        var patterns = new List<SchematronPattern>();
        var index = 0;
        foreach (var pattern in root.Elements(Sch + "pattern"))
        {
            index++;
            var rules = pattern.Elements(Sch + "rule").Select(r => ParseRule(r, sourceName)).ToList();
            patterns.Add(new SchematronPattern((string?)pattern.Attribute("id"), index, rules));
        }

        if (patterns.Count == 0)
        {
            throw new SchematronLoadException($"{sourceName}: no patterns found.");
        }

        var title = root.Element(Sch + "title")?.Value.Trim();
        return new SchematronSchema(title, queryBinding, namespaces, patterns);
    }

    private static SchematronRule ParseRule(XElement rule, string sourceName)
    {
        var context = Required(rule, "context", sourceName);
        var assertions = rule.Elements()
            .Where(e => e.Name == Sch + "assert" || e.Name == Sch + "report")
            .Select(e => new SchematronAssertion(
                e.Name.LocalName == "assert" ? AssertionKind.Assert : AssertionKind.Report,
                Required(e, "test", sourceName),
                (string?)e.Attribute("id"),
                (string?)e.Attribute("flag"),
                (string?)e.Attribute("role"),
                ParseMessage(e)))
            .ToList();

        return new SchematronRule(context, (string?)rule.Attribute("id"), (string?)rule.Attribute("flag"),
            (string?)rule.Attribute("role"), assertions);
    }

    private static List<MessagePart> ParseMessage(XElement assertion)
    {
        var parts = new List<MessagePart>();
        foreach (var node in assertion.Nodes())
        {
            switch (node)
            {
                case XText text:
                    parts.Add(new TextPart(text.Value));
                    break;
                case XElement { Name.LocalName: "value-of" } valueOf when valueOf.Name.Namespace == Sch:
                    parts.Add(new ValueOfPart((string?)valueOf.Attribute("select") ?? "."));
                    break;
                case XElement { Name.LocalName: "name" } name when name.Name.Namespace == Sch:
                    parts.Add(new NamePart((string?)name.Attribute("path")));
                    break;
                case XElement other:
                    // Rich-text markup (for example sch:emph) contributes its text only.
                    parts.Add(new TextPart(other.Value));
                    break;
            }
        }

        return parts;
    }

    private static string Required(XElement element, string attribute, string sourceName) =>
        (string?)element.Attribute(attribute) is { Length: > 0 } value
            ? value
            : throw new SchematronLoadException($"{sourceName}: sch:{element.Name.LocalName} is missing the '{attribute}' attribute.");
}
