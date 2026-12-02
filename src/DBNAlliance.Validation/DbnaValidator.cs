using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.XPath;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Schemas;
using DBNAlliance.Validation.Xml;

namespace DBNAlliance.Validation;

/// <summary>Thrown when a requested profile ID does not exist.</summary>
public sealed class UnknownProfileException(string profileId)
    : ArgumentException($"Unknown profile '{profileId}'. See the list of supported profiles.")
{
    /// <summary>The profile ID that was requested.</summary>
    public string ProfileId { get; } = profileId;
}

/// <summary>
/// Validates DBNAlliance documents in four stages: XML, document type detection, XSD (when
/// configured) and DBNAlliance business rules. Thread-safe; create one instance and reuse it.
/// </summary>
public sealed class DbnaValidator
{
    private readonly RuleSetCatalog _rules;
    private readonly XsdSchemaProvider _schemas;
    private readonly ValidatorOptions _options;

    /// <summary>Creates a validator.</summary>
    public DbnaValidator(RuleSetCatalog rules, XsdSchemaProvider? schemas = null, ValidatorOptions? options = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _schemas = schemas ?? XsdSchemaProvider.Disabled;
        _options = options ?? new ValidatorOptions();
    }

    /// <summary>The rule catalog in use.</summary>
    public RuleSetCatalog Rules => _rules;

    /// <summary>The schema provider in use.</summary>
    public XsdSchemaProvider Schemas => _schemas;

    /// <summary>Reads a document from a stream (up to the size limit) and validates it.</summary>
    /// <param name="input">The XML document.</param>
    /// <param name="profileId">Optional profile ID; when omitted the profile is detected from the document.</param>
    /// <param name="cancellationToken">Cancels reading the stream.</param>
    /// <exception cref="UnknownProfileException">The profile ID does not exist.</exception>
    public async Task<ValidationReport> ValidateAsync(Stream input, string? profileId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var requested = ResolveProfile(profileId);

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > _options.MaxDocumentBytes)
            {
                return TooLarge();
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length == 0 ? Empty() : Run(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), requested, depth: 0);
    }

    /// <summary>Validates a document held in memory.</summary>
    /// <exception cref="UnknownProfileException">The profile ID does not exist.</exception>
    public ValidationReport Validate(ReadOnlyMemory<byte> document, string? profileId = null)
    {
        var requested = ResolveProfile(profileId);
        if (document.IsEmpty)
        {
            return Empty();
        }

        return document.Length > _options.MaxDocumentBytes ? TooLarge() : Run(document, requested, depth: 0);
    }

    private static DocumentProfile? ResolveProfile(string? profileId) =>
        string.IsNullOrWhiteSpace(profileId)
            ? null
            : DocumentProfiles.Find(profileId) ?? throw new UnknownProfileException(profileId);

    private ValidationReport Run(ReadOnlyMemory<byte> bytes, DocumentProfile? requested, int depth)
    {
        var stopwatch = Stopwatch.StartNew();
        var findings = new List<Finding>();
        var checks = new List<StageResult>();
        var maxCharacters = _options.MaxDocumentBytes;

        // Stage 1: read the XML safely.
        XPathDocument document;
        try
        {
            document = SecureXml.Load(bytes, maxCharacters);
            checks.Add(new StageResult { Stage = ValidationStage.Xml, Status = CheckStatus.Passed });
        }
        catch (XmlException ex)
        {
            findings.Add(new Finding
            {
                Severity = Severity.Fatal,
                Stage = ValidationStage.Xml,
                Message = SecureXml.Describe(ex),
                Line = ex.LineNumber > 0 ? ex.LineNumber : null,
                Column = ex.LinePosition > 0 ? ex.LinePosition : null,
            });
            checks.Add(new StageResult { Stage = ValidationStage.Xml, Status = CheckStatus.Failed });
            return Finish(new DocumentInfo(), checks, findings, false, [], null, stopwatch, skipFrom: ValidationStage.Detection);
        }

        var navigator = document.CreateNavigator();

        // Stage 2: work out the document type.
        var detection = DocumentDetector.Detect(navigator, requested);
        var info = new DocumentInfo
        {
            RootElement = detection.RootElement,
            RootNamespace = detection.RootNamespace,
            CustomizationId = detection.CustomizationId,
            ProfileId = detection.Profile?.Id,
            ProfileName = detection.Profile?.Name,
            DetectedBy = detection.DetectedBy,
        };

        if (detection.Problem is not null || detection.Profile is null)
        {
            findings.Add(new Finding
            {
                Severity = Severity.Fatal,
                Stage = ValidationStage.Detection,
                Message = detection.Problem ?? "The document type could not be determined.",
                Location = "/",
            });
            checks.Add(new StageResult { Stage = ValidationStage.Detection, Status = CheckStatus.Failed });
            return Finish(info, checks, findings, false, [], null, stopwatch, skipFrom: ValidationStage.Schema);
        }

        if (detection.Warning is not null)
        {
            findings.Add(new Finding
            {
                Severity = Severity.Warning,
                Stage = ValidationStage.Detection,
                Message = detection.Warning,
                Location = "/",
            });
        }

        var profile = detection.Profile;
        checks.Add(new StageResult
        {
            Stage = ValidationStage.Detection,
            Status = CheckStatus.Passed,
            Detail = $"{profile.Name} ({profile.Specification})",
        });

        // Stage 3: XML Schema, when configured.
        checks.Add(_schemas.Validate(bytes, profile.RootNamespace, maxCharacters, findings, _options.MaxFindings));

        // Stage 4: DBNAlliance business rules.
        var truncated = findings.Count >= _options.MaxFindings;
        Schematron.SchematronRun? run = null;
        var ruleSet = _rules.For(profile);
        if (ruleSet is null)
        {
            checks.Add(new StageResult
            {
                Stage = ValidationStage.BusinessRules,
                Status = CheckStatus.NotApplicable,
                Detail = $"DBNAlliance publishes no Schematron rules for {profile.Name}.",
            });
        }
        else
        {
            run = ruleSet.Run(navigator, Math.Max(0, _options.MaxFindings - findings.Count));
            findings.AddRange(run.Findings);
            truncated |= run.Truncated;
            var failed = run.Findings.Any(f => f.Severity >= Severity.Error);
            checks.Add(new StageResult
            {
                Stage = ValidationStage.BusinessRules,
                Status = failed ? CheckStatus.Failed : CheckStatus.Passed,
                Detail = ruleSet.Name,
                RulesEvaluated = run.AssertionsEvaluated,
            });
        }

        // Payloads of an XHE envelope are validated as documents in their own right.
        var payloads = new List<ValidationReport>();
        if (profile.IsEnvelope && depth == 0 && _options.ValidateEnvelopePayloads)
        {
            foreach (var payload in EnvelopePayloads(navigator).Take(_options.MaxPayloads))
            {
                payloads.Add(Run(Encoding.UTF8.GetBytes(payload), null, depth + 1));
            }
        }

        return Finish(info, checks, findings, truncated, payloads, run, stopwatch, skipFrom: null);
    }

    private static IEnumerable<string> EnvelopePayloads(XPathNavigator envelope)
    {
        var resolver = new XmlNamespaceManager(new NameTable());
        resolver.AddNamespace("xhe", DocumentProfiles.Xhe);
        resolver.AddNamespace("xha", DocumentProfiles.XheAggregate);

        foreach (XPathNavigator content in envelope.Select("/xhe:XHE/xha:Payloads/xha:Payload/xha:PayloadContent/*", resolver))
        {
            yield return content.OuterXml;
        }
    }

    private ValidationReport Finish(
        DocumentInfo info,
        List<StageResult> checks,
        List<Finding> findings,
        bool truncated,
        IReadOnlyList<ValidationReport> payloads,
        Schematron.SchematronRun? run,
        Stopwatch stopwatch,
        ValidationStage? skipFrom)
    {
        if (skipFrom is not null)
        {
            foreach (var stage in Enum.GetValues<ValidationStage>().Where(s => s >= skipFrom))
            {
                checks.Add(new StageResult { Stage = stage, Status = CheckStatus.Skipped, Detail = "Not run because an earlier stage failed." });
            }
        }

        var invalid = findings.Any(f => f.Severity >= Severity.Error) || payloads.Any(p => !p.Valid);
        var complete = checks.All(c => c.Status != CheckStatus.Skipped) && payloads.All(p => p.Complete);

        return new ValidationReport
        {
            Status = invalid ? ValidationStatus.Invalid : ValidationStatus.Valid,
            Complete = complete,
            Document = info,
            Checks = checks,
            Summary = new FindingSummary(
                findings.Count(f => f.Severity == Severity.Fatal),
                findings.Count(f => f.Severity == Severity.Error),
                findings.Count(f => f.Severity == Severity.Warning),
                findings.Count(f => f.Severity == Severity.Information)),
            Findings = findings,
            FindingsTruncated = truncated,
            Payloads = payloads,
            RulesSource = _rules.Source,
            DurationMs = stopwatch.ElapsedMilliseconds,
            SchematronRun = run,
        };
    }

    private ValidationReport TooLarge() =>
        XmlFailure($"The document is larger than the maximum of {_options.MaxDocumentBytes:N0} bytes.");

    private ValidationReport Empty() => XmlFailure("The document is empty.");

    private ValidationReport XmlFailure(string message)
    {
        var findings = new List<Finding>
        {
            new()
            {
                Severity = Severity.Fatal,
                Stage = ValidationStage.Xml,
                Message = message,
            },
        };
        var checks = new List<StageResult> { new() { Stage = ValidationStage.Xml, Status = CheckStatus.Failed } };
        return Finish(new DocumentInfo(), checks, findings, false, [], null, Stopwatch.StartNew(), ValidationStage.Detection);
    }
}
