using System.Text;

namespace DBNAlliance.Validation.Schematron;

/// <summary>
/// Turns a Schematron rule context (an XSLT match pattern) into an XPath expression that selects
/// every node the pattern matches.
/// </summary>
/// <remarks>
/// A relative pattern such as <c>cbc:TaxTypeCode</c> or <c>cbc:UBLVersionID[1]</c> matches a node
/// wherever it appears, which is what <c>//cbc:TaxTypeCode</c> selects from the root. Positional
/// predicates keep their meaning: <c>//cbc:UBLVersionID[1]</c> is the first UBLVersionID child of
/// each parent, as in XSLT. Patterns that already start with <c>/</c> are used as written, and
/// unions are converted branch by branch.
/// </remarks>
internal static class MatchPattern
{
    public static string ToSelectExpression(string pattern)
    {
        var branches = SplitUnion(pattern)
            .Select(b => b.Trim())
            .Where(b => b.Length > 0)
            .Select(b => b.StartsWith('/') ? b : "//" + b)
            .ToList();

        if (branches.Count == 0)
        {
            throw new SchematronLoadException($"Empty rule context '{pattern}'.");
        }

        return string.Join(" | ", branches);
    }

    /// <summary>Splits on top-level <c>|</c>, ignoring bars inside predicates, parentheses and string literals.</summary>
    internal static IEnumerable<string> SplitUnion(string pattern)
    {
        var depth = 0;
        char? quote = null;
        var current = new StringBuilder();

        foreach (var c in pattern)
        {
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }

                current.Append(c);
                continue;
            }

            switch (c)
            {
                case '\'' or '"':
                    quote = c;
                    break;
                case '[' or '(':
                    depth++;
                    break;
                case ']' or ')':
                    depth--;
                    break;
                case '|' when depth == 0:
                    yield return current.ToString();
                    current.Clear();
                    continue;
            }

            current.Append(c);
        }

        yield return current.ToString();
    }
}
