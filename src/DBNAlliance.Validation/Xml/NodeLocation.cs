using System.Text;
using System.Xml;
using System.Xml.XPath;

namespace DBNAlliance.Validation.Xml;

/// <summary>Describes where a node is, for reports.</summary>
internal static class NodeLocation
{
    /// <summary>
    /// Builds an XPath-style path such as <c>/Invoice[1]/cac:TaxTotal[2]/cbc:TaxAmount[1]</c>,
    /// using the prefixes as written in the document so users can find the node in their file.
    /// </summary>
    public static string Path(XPathNavigator node)
    {
        var steps = new List<string>();
        var current = node.Clone();

        while (current.NodeType != XPathNodeType.Root)
        {
            switch (current.NodeType)
            {
                case XPathNodeType.Element:
                    steps.Add($"{current.Name}[{ElementPosition(current)}]");
                    break;
                case XPathNodeType.Attribute:
                    steps.Add("@" + current.Name);
                    break;
                case XPathNodeType.Text:
                case XPathNodeType.Whitespace:
                case XPathNodeType.SignificantWhitespace:
                    steps.Add("text()");
                    break;
                case XPathNodeType.Comment:
                    steps.Add("comment()");
                    break;
                case XPathNodeType.ProcessingInstruction:
                    steps.Add($"processing-instruction('{current.Name}')");
                    break;
                case XPathNodeType.Namespace:
                    steps.Add($"namespace::{current.Name}");
                    break;
            }

            if (!current.MoveToParent())
            {
                break;
            }
        }

        if (steps.Count == 0)
        {
            return "/";
        }

        steps.Reverse();
        var builder = new StringBuilder();
        foreach (var step in steps)
        {
            builder.Append('/').Append(step);
        }

        return builder.ToString();
    }

    /// <summary>1-based line and column of the node in the source document, when available.</summary>
    public static (int? Line, int? Column) Position(XPathNavigator node)
    {
        if (node is IXmlLineInfo info && info.HasLineInfo() && info.LineNumber > 0)
        {
            return (info.LineNumber, info.LinePosition);
        }

        return (null, null);
    }

    /// <summary>
    /// A key that identifies a node uniquely within one document, used to apply Schematron's
    /// rule that a node is handled by only the first matching rule in a pattern.
    /// </summary>
    public static string Key(XPathNavigator node)
    {
        if (node is IXmlLineInfo info && info.HasLineInfo() && info.LineNumber > 0)
        {
            return $"{(int)node.NodeType}:{info.LineNumber}:{info.LinePosition}:{node.NamespaceURI}:{node.LocalName}";
        }

        return Path(node);
    }

    private static int ElementPosition(XPathNavigator element)
    {
        var position = 1;
        var sibling = element.Clone();
        var localName = element.LocalName;
        var namespaceUri = element.NamespaceURI;

        while (sibling.MoveToPrevious())
        {
            if (sibling.NodeType == XPathNodeType.Element
                && sibling.LocalName == localName
                && sibling.NamespaceURI == namespaceUri)
            {
                position++;
            }
        }

        return position;
    }
}
