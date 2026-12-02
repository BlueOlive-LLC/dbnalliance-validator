using System.Xml.XPath;

namespace DBNAlliance.Validation.Profiles;

/// <summary>What the detector found and decided.</summary>
internal sealed record Detection(
    string? RootElement,
    string? RootNamespace,
    string? CustomizationId,
    DocumentProfile? Profile,
    string? DetectedBy,
    string? Problem,
    string? Warning);

/// <summary>Works out which DBNAlliance profile applies to a document.</summary>
internal static class DocumentDetector
{
    public static Detection Detect(XPathNavigator document, DocumentProfile? requested)
    {
        var root = document.Clone();
        root.MoveToRoot();
        if (!root.MoveToFirstChild())
        {
            return new Detection(null, null, null, null, null, "The document has no root element.", null);
        }

        while (root.NodeType != XPathNodeType.Element)
        {
            if (!root.MoveToNext())
            {
                return new Detection(null, null, null, null, null, "The document has no root element.", null);
            }
        }

        var localName = root.LocalName;
        var namespaceUri = root.NamespaceURI;
        var customizationId = FindCustomizationId(root);

        if (requested is not null)
        {
            var mismatch = requested.RootElement != localName || requested.RootNamespace != namespaceUri
                ? $"The requested profile expects a {requested.RootElement} root element in namespace {requested.RootNamespace}, but the document's root is {localName} in {Describe(namespaceUri)}."
                : null;
            // Fail closed: running rules written for another root would match nothing and look valid.
            return new Detection(localName, namespaceUri, customizationId, requested, "requested", mismatch, null);
        }

        var candidates = DocumentProfiles.All
            .Where(p => p.RootElement == localName && p.RootNamespace == namespaceUri)
            .ToList();

        if (candidates.Count == 0)
        {
            return new Detection(localName, namespaceUri, customizationId, null, null,
                $"'{localName}' in {Describe(namespaceUri)} is not a DBNAlliance document type. " +
                "Supported: UBL 2.3 Invoice, CreditNote, ApplicationResponse, DocumentStatus and DocumentStatusRequest; XHE 1.0 envelopes; ISO 20022 remt.001.001.05 remittance advice.",
                null);
        }

        if (customizationId is not null)
        {
            var exact = candidates.FirstOrDefault(p => p.CustomizationId == customizationId);
            if (exact is not null)
            {
                return new Detection(localName, namespaceUri, customizationId, exact, "customizationId", null, null);
            }
        }

        var fallback = candidates.FirstOrDefault(p => p.IsDefaultForRoot) ?? candidates[0];
        var warning = fallback.CustomizationId is null
            ? null
            : customizationId is null
                ? $"No CustomizationID found. Validated as {fallback.Name}."
                : $"CustomizationID '{customizationId}' is not a known DBNAlliance profile. Validated as {fallback.Name}.";

        return new Detection(localName, namespaceUri, customizationId, fallback, "rootElement", null, warning);
    }

    private static string? FindCustomizationId(XPathNavigator root)
    {
        var child = root.Clone();
        if (!child.MoveToFirstChild())
        {
            return null;
        }

        do
        {
            if (child.NodeType == XPathNodeType.Element
                && child.LocalName == "CustomizationID"
                && (child.NamespaceURI == DocumentProfiles.UblCbc || child.NamespaceURI == DocumentProfiles.XheBasic))
            {
                return child.Value.Trim();
            }
        }
        while (child.MoveToNext());

        return null;
    }

    private static string Describe(string namespaceUri) =>
        namespaceUri.Length == 0 ? "no namespace" : $"namespace {namespaceUri}";
}
