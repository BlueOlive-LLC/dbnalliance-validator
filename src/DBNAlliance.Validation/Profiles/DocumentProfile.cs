namespace DBNAlliance.Validation.Profiles;

/// <summary>A DBNAlliance document type and version, and how to validate it.</summary>
public sealed record DocumentProfile
{
    /// <summary>Stable identifier, for example <c>dbna-core-invoice-1.0</c>. Used in the API's <c>profile</c> parameter.</summary>
    public required string Id { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>The DBNAlliance specification this profile implements.</summary>
    public required string Specification { get; init; }

    /// <summary>Namespace of the root element.</summary>
    public required string RootNamespace { get; init; }

    /// <summary>Local name of the root element.</summary>
    public required string RootElement { get; init; }

    /// <summary>The CustomizationID that identifies this profile, if the document type uses one.</summary>
    public string? CustomizationId { get; init; }

    /// <summary>Embedded Schematron file with the DBNAlliance business rules, or <c>null</c> if none is published.</summary>
    public string? RuleSetFile { get; init; }

    /// <summary>Prefix for generated rule IDs.</summary>
    public required string RuleIdPrefix { get; init; }

    /// <summary>Used when the root element matches but the CustomizationID is missing or unknown.</summary>
    public bool IsDefaultForRoot { get; init; }

    /// <summary><c>true</c> for the XHE envelope, whose payloads are validated too.</summary>
    public bool IsEnvelope { get; init; }
}

/// <summary>The document types DBNAlliance publishes rules or specifications for.</summary>
public static class DocumentProfiles
{
    /// <summary>UBL 2.3 Invoice namespace.</summary>
    public const string UblInvoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";

    /// <summary>UBL 2.3 CreditNote namespace.</summary>
    public const string UblCreditNote = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";

    /// <summary>UBL 2.3 ApplicationResponse namespace.</summary>
    public const string UblApplicationResponse = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";

    /// <summary>UBL 2.3 DocumentStatus namespace.</summary>
    public const string UblDocumentStatus = "urn:oasis:names:specification:ubl:schema:xsd:DocumentStatus-2";

    /// <summary>UBL 2.3 DocumentStatusRequest namespace.</summary>
    public const string UblDocumentStatusRequest = "urn:oasis:names:specification:ubl:schema:xsd:DocumentStatusRequest-2";

    /// <summary>UBL common basic components namespace.</summary>
    public const string UblCbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    /// <summary>OASIS XHE 1.0 envelope namespace.</summary>
    public const string Xhe = "http://docs.oasis-open.org/bdxr/ns/XHE/1/ExchangeHeaderEnvelope";

    /// <summary>XHE basic components namespace.</summary>
    public const string XheBasic = "http://docs.oasis-open.org/bdxr/ns/XHE/1/BasicComponents";

    /// <summary>XHE aggregate components namespace.</summary>
    public const string XheAggregate = "http://docs.oasis-open.org/bdxr/ns/XHE/1/AggregateComponents";

    /// <summary>ISO 20022 remittance advice (remt.001.001.05) namespace.</summary>
    public const string Remittance = "urn:iso:std:iso:20022:tech:xsd:remt.001.001.05";

    /// <summary>All built-in profiles.</summary>
    public static IReadOnlyList<DocumentProfile> All { get; } =
    [
        new()
        {
            Id = "dbna-core-invoice-1.0",
            Name = "Core Invoice",
            Specification = "Profile for Core Invoice v1.1",
            RootNamespace = UblInvoice,
            RootElement = "Invoice",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##DBNAlliance-1.0-data-Core",
            RuleSetFile = "DBNA Core Invoice Profile 1.0 Minimum.sch",
            RuleIdPrefix = "CORE-INV",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-extended-invoice-embedded-1.0",
            Name = "Extended Invoice (embedded attachments)",
            Specification = "Profile for Extended Invoice v1.0",
            RootNamespace = UblInvoice,
            RootElement = "Invoice",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##DBNAlliance-1.0-data-Extended-embeddedattachments",
            RuleSetFile = "DBNA Extended Invoice Profile 1.0 Embedded Minimum.sch",
            RuleIdPrefix = "EXT-EMB",
        },
        new()
        {
            Id = "dbna-extended-invoice-envelope-1.0",
            Name = "Extended Invoice (envelope attachments)",
            Specification = "Profile for Extended Invoice v1.0",
            RootNamespace = UblInvoice,
            RootElement = "Invoice",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##DBNAlliance-1.0-data-Extended-envelopeattachments",
            RuleSetFile = "DBNA Extended Invoice Profile 1.0 Envelope Minimum.sch",
            RuleIdPrefix = "EXT-ENV",
        },
        new()
        {
            Id = "dbna-credit-note-1.0",
            Name = "Credit Note",
            Specification = "Profile for BPC Credit Note v1.0",
            RootNamespace = UblCreditNote,
            RootElement = "CreditNote",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2::CreditNote##DBNAlliance-1.0-data-Core",
            RuleSetFile = "DBNA Credit Note Profile 1.0 Minimum.sch",
            RuleIdPrefix = "CN",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-message-level-response-1.0",
            Name = "Message Level Response",
            Specification = "Profile for Message Level Response v1.0",
            RootNamespace = UblApplicationResponse,
            RootElement = "ApplicationResponse",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2::ApplicationResponse##DBNAlliance-1.0-data-messagelevelresponse",
            RuleIdPrefix = "MLR",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-receipt-acknowledgement-1.0",
            Name = "Receipt Acknowledgement",
            Specification = "Profile for Receipt Acknowledgement v1.0",
            RootNamespace = UblApplicationResponse,
            RootElement = "ApplicationResponse",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2::ApplicationResponse##DBNAlliance-1.0-data-receiptacknowledgement",
            RuleIdPrefix = "RA",
        },
        new()
        {
            Id = "dbna-invoice-status-1.0",
            Name = "Invoice Status",
            Specification = "DBNAlliance invoice status (UBL DocumentStatus)",
            RootNamespace = UblDocumentStatus,
            RootElement = "DocumentStatus",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:DocumentStatus-2::DocumentStatus##DBNAlliance-1.0-data-invoicestatus",
            RuleIdPrefix = "STATUS",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-invoice-status-request-1.0",
            Name = "Invoice Status Request",
            Specification = "DBNAlliance invoice status request (UBL DocumentStatusRequest)",
            RootNamespace = UblDocumentStatusRequest,
            RootElement = "DocumentStatusRequest",
            CustomizationId = "urn:oasis:names:specification:ubl:schema:xsd:DocumentStatusRequest-2::DocumentStatusRequest##DBNAlliance-1.0-data-invoicestatusrequest",
            RuleIdPrefix = "STATUS-REQ",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-xhe-1.0",
            Name = "XHE Envelope",
            Specification = "Profile for XHE Envelope v1.0",
            RootNamespace = Xhe,
            RootElement = "XHE",
            CustomizationId = "http://docs.oasis-open.org/bdxr/ns/XHE/1/ExchangeHeaderEnvelope::XHE##dbnalliance-envelope-1.0",
            RuleSetFile = "DBNA_XHE.sch",
            RuleIdPrefix = "XHE",
            IsDefaultForRoot = true,
            IsEnvelope = true,
        },
        new()
        {
            Id = "dbna-remittance-advice-1.2",
            Name = "Remittance Advice",
            Specification = "Profile for Remittance Advice v1.2.1",
            RootNamespace = Remittance,
            RootElement = "Document",
            RuleSetFile = "remt.001.001.05_dbnalliance_v1.2.sch",
            RuleIdPrefix = "REMT-1.2",
            IsDefaultForRoot = true,
        },
        new()
        {
            Id = "dbna-remittance-advice-1.0",
            Name = "Remittance Advice (v1.0 rules)",
            Specification = "Remittance Advice rules v1.0",
            RootNamespace = Remittance,
            RootElement = "Document",
            RuleSetFile = "remt.001.001.05_dbnalliance_v1.0.sch",
            RuleIdPrefix = "REMT-1.0",
        },
    ];

    /// <summary>Finds a profile by ID, ignoring case.</summary>
    public static DocumentProfile? Find(string id) =>
        All.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}
