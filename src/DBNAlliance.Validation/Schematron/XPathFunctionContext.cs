using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.XPath;
using System.Xml.Xsl;

namespace DBNAlliance.Validation.Schematron;

/// <summary>
/// XPath 1.0 evaluation context for Schematron, with the namespace prefixes declared by the schema
/// and the XPath 2.0 functions that DBNAlliance rules use (<c>matches</c>) plus a few common ones.
/// Any other function is rejected when the rule set is compiled, so nothing is skipped silently.
/// </summary>
/// <remarks>
/// The context is effectively immutable once constructed: namespaces are added in the constructor
/// and functions are resolved only while expressions are being compiled. It is therefore safe to
/// share between the per-request clones of compiled expressions.
/// </remarks>
internal sealed class XPathFunctionContext : XsltContext
{
    private readonly TimeSpan _regexTimeout;

    public XPathFunctionContext(IEnumerable<KeyValuePair<string, string>> namespaces, TimeSpan regexTimeout)
        : base(new NameTable())
    {
        _regexTimeout = regexTimeout;
        foreach (var (prefix, uri) in namespaces)
        {
            AddNamespace(prefix, uri);
        }
    }

    /// <summary>The functions beyond XPath 1.0 that this context provides.</summary>
    public static IReadOnlyList<string> ExtensionFunctions { get; } =
        ["matches", "exists", "empty", "lower-case", "upper-case", "ends-with"];

    public override bool Whitespace => true;

    public override IXsltContextFunction ResolveFunction(string prefix, string name, XPathResultType[] argTypes)
    {
        // XPath 2.0 functions are in the default function namespace (no prefix) or "fn:".
        if (prefix.Length != 0 && prefix != "fn")
        {
            throw new XPathException($"Function '{prefix}:{name}' is not supported.");
        }

        return name switch
        {
            "matches" => new MatchesFunction(_regexTimeout),
            "exists" => new NodeSetTestFunction(expectNodes: true),
            "empty" => new NodeSetTestFunction(expectNodes: false),
            "lower-case" => new CaseFunction(upper: false),
            "upper-case" => new CaseFunction(upper: true),
            "ends-with" => new EndsWithFunction(),
            _ => throw new XPathException($"Function '{name}()' is not supported by this validator."),
        };
    }

    public override IXsltContextVariable ResolveVariable(string prefix, string name) =>
        throw new XPathException($"Variable '${name}' is not supported.");

    public override bool PreserveWhitespace(XPathNavigator node) => true;

    public override int CompareDocument(string baseUri, string nextbaseUri) =>
        string.CompareOrdinal(baseUri, nextbaseUri);

    /// <summary>Converts an XPath argument value to its string value, as the XPath string() function does.</summary>
    internal static string ToXPathString(object? value) => value switch
    {
        null => string.Empty,
        string s => s,
        bool b => b ? "true" : "false",
        double d => FormatNumber(d),
        XPathNodeIterator iterator => iterator.MoveNext() ? iterator.Current?.Value ?? string.Empty : string.Empty,
        XPathNavigator navigator => navigator.Value,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
    };

    private static string FormatNumber(double d)
    {
        if (double.IsNaN(d))
        {
            return "NaN";
        }

        if (double.IsInfinity(d))
        {
            return d > 0 ? "Infinity" : "-Infinity";
        }

        return d == Math.Floor(d) && Math.Abs(d) < 1e15
            ? ((long)d).ToString(CultureInfo.InvariantCulture)
            : d.ToString("R", CultureInfo.InvariantCulture);
    }

    private sealed class MatchesFunction(TimeSpan timeout) : IXsltContextFunction
    {
        private static readonly ConcurrentDictionary<(string Pattern, string Flags), Regex> Cache = new();

        public int Minargs => 2;

        public int Maxargs => 3;

        public XPathResultType ReturnType => XPathResultType.Boolean;

        public XPathResultType[] ArgTypes { get; } =
            [XPathResultType.String, XPathResultType.String, XPathResultType.String];

        public object Invoke(XsltContext xsltContext, object[] args, XPathNavigator docContext)
        {
            var input = ToXPathString(args[0]);
            var pattern = ToXPathString(args[1]);
            var flags = args.Length > 2 ? ToXPathString(args[2]) : string.Empty;

            var regex = Cache.GetOrAdd((pattern, flags), key => new Regex(key.Pattern, ToOptions(key.Flags), timeout));
            return regex.IsMatch(input);
        }

        private static RegexOptions ToOptions(string flags)
        {
            var options = RegexOptions.CultureInvariant;
            foreach (var flag in flags)
            {
                options |= flag switch
                {
                    'i' => RegexOptions.IgnoreCase,
                    'm' => RegexOptions.Multiline,
                    's' => RegexOptions.Singleline,
                    'x' => RegexOptions.IgnorePatternWhitespace,
                    _ => throw new XPathException($"matches(): unsupported flag '{flag}'."),
                };
            }

            return options;
        }
    }

    private sealed class NodeSetTestFunction(bool expectNodes) : IXsltContextFunction
    {
        public int Minargs => 1;

        public int Maxargs => 1;

        public XPathResultType ReturnType => XPathResultType.Boolean;

        public XPathResultType[] ArgTypes { get; } = [XPathResultType.Any];

        public object Invoke(XsltContext xsltContext, object[] args, XPathNavigator docContext)
        {
            // A node-set is empty when it has no nodes; any single atomic value is a non-empty sequence.
            var hasItems = args[0] is not XPathNodeIterator iterator || iterator.MoveNext();
            return expectNodes ? hasItems : !hasItems;
        }
    }

    private sealed class CaseFunction(bool upper) : IXsltContextFunction
    {
        public int Minargs => 1;

        public int Maxargs => 1;

        public XPathResultType ReturnType => XPathResultType.String;

        public XPathResultType[] ArgTypes { get; } = [XPathResultType.String];

        public object Invoke(XsltContext xsltContext, object[] args, XPathNavigator docContext)
        {
            var value = ToXPathString(args[0]);
            return upper ? value.ToUpperInvariant() : value.ToLowerInvariant();
        }
    }

    private sealed class EndsWithFunction : IXsltContextFunction
    {
        public int Minargs => 2;

        public int Maxargs => 2;

        public XPathResultType ReturnType => XPathResultType.Boolean;

        public XPathResultType[] ArgTypes { get; } = [XPathResultType.String, XPathResultType.String];

        public object Invoke(XsltContext xsltContext, object[] args, XPathNavigator docContext) =>
            ToXPathString(args[0]).EndsWith(ToXPathString(args[1]), StringComparison.Ordinal);
    }
}
