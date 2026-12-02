namespace DBNAlliance.Validation.Reports;

/// <summary>How serious a finding is.</summary>
public enum Severity
{
    /// <summary>Informational only. Does not affect validity.</summary>
    Information,

    /// <summary>Should be fixed, but the document is still valid.</summary>
    Warning,

    /// <summary>The document is invalid.</summary>
    Error,

    /// <summary>The document is invalid and processing should stop.</summary>
    Fatal,
}

/// <summary>The validation stage that produced a finding.</summary>
public enum ValidationStage
{
    /// <summary>Reading the XML: well-formedness, encoding, size and security limits.</summary>
    Xml,

    /// <summary>Working out which DBNAlliance document type and profile the document is.</summary>
    Detection,

    /// <summary>Structure checks against the XML Schema (XSD).</summary>
    Schema,

    /// <summary>DBNAlliance business rules (Schematron).</summary>
    BusinessRules,
}

/// <summary>The outcome of one stage.</summary>
public enum CheckStatus
{
    /// <summary>The stage ran and found no errors.</summary>
    Passed,

    /// <summary>The stage ran and found at least one error.</summary>
    Failed,

    /// <summary>The stage did not run, for the reason given in the detail.</summary>
    Skipped,

    /// <summary>DBNAlliance publishes no rules or schema for this stage and document type.</summary>
    NotApplicable,
}

/// <summary>Overall result of validating one document.</summary>
public enum ValidationStatus
{
    /// <summary>Every stage that ran passed.</summary>
    Valid,

    /// <summary>At least one error or fatal finding.</summary>
    Invalid,
}

/// <summary>One problem or observation found in the document.</summary>
public sealed record Finding
{
    /// <summary>How serious the finding is.</summary>
    public required Severity Severity { get; init; }

    /// <summary>The stage that produced it.</summary>
    public required ValidationStage Stage { get; init; }

    /// <summary>Stable identifier of the rule, for example <c>CORE-INV-P04-A01</c> or <c>remt.001-001-001</c>.</summary>
    public string? RuleId { get; init; }

    /// <summary>Human-readable message. For business rules, this is the official DBNAlliance rule text.</summary>
    public required string Message { get; init; }

    /// <summary>XPath-style location of the node, using the document's own prefixes.</summary>
    public string? Location { get; init; }

    /// <summary>1-based line number in the submitted document, when known.</summary>
    public int? Line { get; init; }

    /// <summary>1-based column number in the submitted document, when known.</summary>
    public int? Column { get; init; }

    /// <summary>For business rules: the Schematron rule context.</summary>
    public string? Context { get; init; }

    /// <summary>For business rules: the Schematron test expression.</summary>
    public string? Test { get; init; }
}

/// <summary>The result of one validation stage.</summary>
public sealed record StageResult
{
    /// <summary>The stage.</summary>
    public required ValidationStage Stage { get; init; }

    /// <summary>Its outcome.</summary>
    public required CheckStatus Status { get; init; }

    /// <summary>Why a stage was skipped or not applicable, or which rule set or schema was used.</summary>
    public string? Detail { get; init; }

    /// <summary>For business rules: how many assertions were evaluated.</summary>
    public int? RulesEvaluated { get; init; }
}

/// <summary>What the validator found out about the document.</summary>
public sealed record DocumentInfo
{
    /// <summary>Local name of the root element, for example <c>Invoice</c>.</summary>
    public string? RootElement { get; init; }

    /// <summary>Namespace of the root element.</summary>
    public string? RootNamespace { get; init; }

    /// <summary>The CustomizationID found in the document, if any.</summary>
    public string? CustomizationId { get; init; }

    /// <summary>The DBNAlliance profile used for validation.</summary>
    public string? ProfileId { get; init; }

    /// <summary>Display name of the profile.</summary>
    public string? ProfileName { get; init; }

    /// <summary>How the profile was chosen: <c>customizationId</c>, <c>rootElement</c> or <c>requested</c>.</summary>
    public string? DetectedBy { get; init; }
}

/// <summary>Counts of findings by severity.</summary>
public sealed record FindingSummary(int Fatal, int Errors, int Warnings, int Information);

/// <summary>Where the business rules came from.</summary>
public sealed record RulesSource(string Repository, string Commit, string? CommitDate);

/// <summary>The full result of validating a document.</summary>
public sealed record ValidationReport
{
    /// <summary><c>true</c> when the document has no error or fatal findings.</summary>
    public bool Valid => Status == ValidationStatus.Valid;

    /// <summary>Overall status.</summary>
    public required ValidationStatus Status { get; init; }

    /// <summary>
    /// <c>true</c> when every stage that applies to this document actually ran.
    /// <c>false</c> means a stage was skipped (for example, no XSD was configured),
    /// so a <see cref="Valid"/> result covers only the stages listed as passed.
    /// </summary>
    public required bool Complete { get; init; }

    /// <summary>What was detected about the document.</summary>
    public required DocumentInfo Document { get; init; }

    /// <summary>One entry per validation stage, in order.</summary>
    public required IReadOnlyList<StageResult> Checks { get; init; }

    /// <summary>Counts by severity.</summary>
    public required FindingSummary Summary { get; init; }

    /// <summary>All findings, in document order within each stage.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary><c>true</c> if findings were cut off at the configured maximum.</summary>
    public bool FindingsTruncated { get; init; }

    /// <summary>For an XHE envelope: one report per payload document.</summary>
    public IReadOnlyList<ValidationReport> Payloads { get; init; } = [];

    /// <summary>Where the business rules came from.</summary>
    public required RulesSource RulesSource { get; init; }

    /// <summary>Time taken, in milliseconds.</summary>
    public long DurationMs { get; init; }

    /// <summary>
    /// Raw Schematron events (patterns, fired rules, assertions) for SVRL output.
    /// Not serialized to JSON.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Schematron.SchematronRun? SchematronRun { get; init; }
}
