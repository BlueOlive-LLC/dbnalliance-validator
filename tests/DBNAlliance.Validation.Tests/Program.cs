using System.Text;
using System.Text.Json;
using System.Xml;
using DBNAlliance.Validation;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Schemas;
using DBNAlliance.Validation.Schematron;

var t = new TestRunner();
var data = Path.Combine(AppContext.BaseDirectory, "TestData");
string Read(string file) => File.ReadAllText(Path.Combine(data, file));

var catalog = new RuleSetCatalog();
var validator = new DbnaValidator(catalog);
ValidationReport Validate(string xml, string? profile = null) => validator.Validate(Encoding.UTF8.GetBytes(xml), profile);

// ------------------------------------------------------------------ rule loading
t.Section("Official rule sets");
t.Check("all 7 embedded DBNAlliance rule sets compile", catalog.Count == 7, $"compiled {catalog.Count}");
t.Check("rules source is pinned to a published-documents commit", catalog.Source.Commit.Length == 40, catalog.Source.Commit);
foreach (var profile in DocumentProfiles.All.Where(p => p.RuleSetFile is not null))
{
    var rules = catalog.For(profile);
    t.Check($"{profile.Id} has rules", rules is { AssertionCount: > 0 }, $"{rules?.AssertionCount} assertions");
}

var remt = catalog.For(DocumentProfiles.Find("dbna-remittance-advice-1.2")!)!;
t.Check("remittance v1.2 keeps the official assertion IDs", remt.Rules.Any(r => r.RuleId == "remt.001-001-001"));
t.Check("remittance v1.2 'fatal' flags map to Fatal severity", remt.Rules.All(r => r.Severity == Severity.Fatal));

// ------------------------------------------------------------------ core invoice
t.Section("Core Invoice (official DBNAlliance sample)");
var official = Read("DBNA000005UBLInvoice.xml");
var report = Validate(official);
t.Check("detected as Core Invoice by CustomizationID",
    report.Document.ProfileId == "dbna-core-invoice-1.0" && report.Document.DetectedBy == "customizationId", report.Document.ProfileId);
t.Check("official sample passes the official rules", report.Valid, Describe(report));
t.Check("business rules ran and evaluated assertions",
    report.Checks.Single(c => c.Stage == ValidationStage.BusinessRules) is { Status: CheckStatus.Passed, RulesEvaluated: > 0 });
t.Check("schema stage reported as skipped when no XSD is configured, never as passed",
    report.Checks.Single(c => c.Stage == ValidationStage.Schema).Status == CheckStatus.Skipped);
t.Check("report is marked incomplete when a stage was skipped", !report.Complete);

var badCurrency = Validate(official.Replace("<cbc:DocumentCurrencyCode>USD<", "<cbc:DocumentCurrencyCode>XYZ<", StringComparison.Ordinal));
var currency = badCurrency.Findings.FirstOrDefault(f => f.Stage == ValidationStage.BusinessRules);
t.Check("invalid currency code fails", !badCurrency.Valid && currency is not null);
t.Check("finding carries the official DBNAlliance message", currency?.Message.Contains("ISO 4217", StringComparison.Ordinal) == true, currency?.Message);
t.Check("finding has location, line and column",
    currency is { Location: "/Invoice[1]/cbc:DocumentCurrencyCode[1]", Line: > 0, Column: > 0 }, $"{currency?.Location} line {currency?.Line}:{currency?.Column}");
t.Check("finding has a stable rule ID", currency?.RuleId == "CORE-INV-P04-A01", currency?.RuleId);

var badVersion = Validate(official.Replace("<cbc:UBLVersionID>2.3<", "<cbc:UBLVersionID>2.1<", StringComparison.Ordinal));
t.Check("UBL version other than 2.3 fails", !badVersion.Valid);

var badUnit = Validate(official.Replace("unitCode=\"EA\"", "unitCode=\"XX9\"", StringComparison.Ordinal));
t.Check("invalid unit code attribute fails once per line (3 lines)",
    badUnit.Findings.Count(f => f.Context == "cbc:InvoicedQuantity/@unitCode") == 3, $"{badUnit.Findings.Count} findings");
t.Check("attribute finding points at the attribute",
    badUnit.Findings.First().Location?.EndsWith("/@unitCode", StringComparison.Ordinal) == true, badUnit.Findings.First().Location);

var unknownCustomization = Validate(official.Replace("DBNAlliance-1.0-data-Core<", "DBNAlliance-9.9-data-Other<", StringComparison.Ordinal));
t.Check("unknown CustomizationID falls back to Core Invoice with a warning",
    unknownCustomization.Document.DetectedBy == "rootElement"
    && unknownCustomization.Findings.Any(f => f.Stage == ValidationStage.Detection && f.Severity == Severity.Warning));
t.Check("...and the CustomizationID rule then fails", !unknownCustomization.Valid);

var extended = Validate(official.Replace("DBNAlliance-1.0-data-Core<", "DBNAlliance-1.0-data-Extended-embeddedattachments<", StringComparison.Ordinal));
t.Check("Extended Invoice (embedded) detected by CustomizationID", extended.Document.ProfileId == "dbna-extended-invoice-embedded-1.0", extended.Document.ProfileId);
t.Check("Extended Invoice (embedded) passes its rules", extended.Valid, Describe(extended));

// ------------------------------------------------------------------ credit note
t.Section("Credit Note");
var creditNote = Validate(Read("credit-note-core.xml"));
t.Check("credit note detected", creditNote.Document.ProfileId == "dbna-credit-note-1.0");
t.Check("credit note passes", creditNote.Valid, Describe(creditNote));

// ------------------------------------------------------------------ XHE
t.Section("XHE envelope with payload");
var xhe = Read("xhe-core-invoice.xml");
var envelope = Validate(xhe);
t.Check("XHE envelope detected", envelope.Document.ProfileId == "dbna-xhe-1.0");
t.Check("XHE envelope passes", envelope.Valid, Describe(envelope));
t.Check("payload invoice validated separately", envelope.Payloads.Count == 1 && envelope.Payloads[0].Document.ProfileId == "dbna-core-invoice-1.0");
t.Check("payload passes", envelope.Payloads.FirstOrDefault()?.Valid == true, envelope.Payloads.Count > 0 ? Describe(envelope.Payloads[0]) : "no payload");

var noToParty = Validate(System.Text.RegularExpressions.Regex.Replace(xhe, "<xha:ToParty>.*?</xha:ToParty>", string.Empty, System.Text.RegularExpressions.RegexOptions.Singleline));
t.Check("XHE without ToParty fails with the official message",
    !noToParty.Valid && noToParty.Findings.Any(f => f.Message == "The xha:ToParty element is missing."), Describe(noToParty));

var badPayload = Validate(xhe.Replace("<cbc:DocumentCurrencyCode>USD<", "<cbc:DocumentCurrencyCode>XYZ<", StringComparison.Ordinal));
t.Check("invalid payload makes the envelope invalid", !badPayload.Valid && badPayload.Findings.Count == 0 && !badPayload.Payloads[0].Valid);

// ------------------------------------------------------------------ remittance
t.Section("Remittance Advice (uses XPath 2.0 matches())");
var remittance = Validate(Read("remittance-advice-valid.xml"));
t.Check("remittance detected as v1.2 by default", remittance.Document.ProfileId == "dbna-remittance-advice-1.2");
t.Check("valid remittance passes", remittance.Valid, Describe(remittance));

var badRemittance = Validate(Read("remittance-advice-invalid.xml"));
t.Check("unsupported Ustrd is reported as fatal with its official ID",
    badRemittance.Findings.Any(f => f.RuleId == "remt.001-001-001" && f.Severity == Severity.Fatal), Describe(badRemittance));
t.Check("invalid country code is caught by matches()",
    badRemittance.Findings.Any(f => f.Message.Contains("ISO 3166", StringComparison.Ordinal)), Describe(badRemittance));

var remittance10 = Validate(Read("remittance-advice-valid.xml"), "dbna-remittance-advice-1.0");
t.Check("v1.0 rules can be requested explicitly", remittance10.Document.ProfileId == "dbna-remittance-advice-1.0" && remittance10.Document.DetectedBy == "requested");

// ------------------------------------------------------------------ known issues in the official rules
// These pin the behavior of the published rules as they are today, so a rules update that changes
// them is noticed. See "Notes on the official rules" in the README.
t.Section("Known issues in the official DBNAlliance rules (pinned)");
var creditNoteBadUnit = Validate(Read("credit-note-core.xml").Replace("unitCode=\"EA\"", "unitCode=\"NOT-A-UNIT\"", StringComparison.Ordinal));
t.Check("credit note rules do not check CreditedQuantity unit codes (they check InvoicedQuantity)", creditNoteBadUnit.Valid);
var remtTaxCode = Validate(Read("remittance-advice-valid.xml").Replace(
    "<RmtdAmt Ccy=\"USD\">32809.85</RmtdAmt></RfrdDocAmt>",
    "<RmtdAmt Ccy=\"USD\">32809.85</RmtdAmt><TaxAmt><Tp><Cd>STAT</Cd></Tp><Amt Ccy=\"USD\">0.00</Amt></TaxAmt></RfrdDocAmt>",
    StringComparison.Ordinal));
t.Check("remittance rule remt.001-009-001 rejects a tax amount type code that rule remt.001-025 allows",
    remtTaxCode.Findings.Any(f => f.RuleId == "remt.001-009-001") && !remtTaxCode.Findings.Any(f => f.Message.Contains("Tax amount type", StringComparison.Ordinal)),
    Describe(remtTaxCode));

// ------------------------------------------------------------------ detection
t.Section("Detection");
var unknownRoot = Validate("<Order xmlns='urn:oasis:names:specification:ubl:schema:xsd:Order-2'/>");
t.Check("unsupported document type is fatal", !unknownRoot.Valid && unknownRoot.Findings.Single().Stage == ValidationStage.Detection);
var wrongProfile = Validate(official, "dbna-credit-note-1.0");
t.Check("requesting a profile that does not match the root fails closed", !wrongProfile.Valid, Describe(wrongProfile));
t.Check("unknown profile ID throws", Throws<UnknownProfileException>(() => Validate(official, "no-such-profile")));
var mlr = Validate("<ApplicationResponse xmlns='urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2' xmlns:cbc='urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'><cbc:CustomizationID>urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2::ApplicationResponse##DBNAlliance-1.0-data-receiptacknowledgement</cbc:CustomizationID></ApplicationResponse>");
t.Check("receipt acknowledgement detected, rules marked not applicable",
    mlr.Document.ProfileId == "dbna-receipt-acknowledgement-1.0"
    && mlr.Checks.Single(c => c.Stage == ValidationStage.BusinessRules).Status == CheckStatus.NotApplicable);

// ------------------------------------------------------------------ security
t.Section("Security and robustness");
var xxe = Validate("<?xml version='1.0'?><!DOCTYPE r [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><r>&x;</r>");
t.Check("external entities (XXE) are rejected", !xxe.Valid && xxe.Findings.Single().Message.Contains("DTD", StringComparison.Ordinal), xxe.Findings.FirstOrDefault()?.Message);
var laughs = Validate("<?xml version='1.0'?><!DOCTYPE r [<!ENTITY a 'aaaaaaaaaa'><!ENTITY b '&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;'><!ENTITY c '&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;'>]><r>&c;</r>");
t.Check("entity expansion (billion laughs) is rejected", !laughs.Valid && laughs.Findings.Single().Stage == ValidationStage.Xml);
var malformed = Validate("<Invoice>\n  <cbc:ID>1</Invoice>");
t.Check("malformed XML reports line and column", malformed.Findings.Single() is { Stage: ValidationStage.Xml, Line: > 0 }, malformed.Findings.Single().Message);
var small = new DbnaValidator(catalog, options: new ValidatorOptions { MaxDocumentBytes = 100 });
t.Check("an empty document gets a clear message", Validate(string.Empty).Findings.Single().Message == "The document is empty.");
t.Check("documents over the size limit are rejected", !small.Validate(Encoding.UTF8.GetBytes(official)).Valid);
var async = await validator.ValidateAsync(new MemoryStream(Encoding.UTF8.GetBytes(official)));
t.Check("stream API gives the same result", async.Valid && async.Summary == report.Summary);
var parallel = Enumerable.Range(0, 64).AsParallel().Select(i => Validate(i % 2 == 0 ? official : xhe).Valid).ToList();
t.Check("64 parallel validations are all correct (thread safety)", parallel.All(v => v));

// ------------------------------------------------------------------ engine semantics
t.Section("Schematron engine");
const string firstMatch = """
    <sch:schema xmlns:sch="http://purl.oclc.org/dsdl/schematron" queryBinding="xslt2">
      <sch:pattern id="p">
        <sch:rule context="item[@special]"><sch:assert test="false()">special</sch:assert></sch:rule>
        <sch:rule context="item"><sch:assert test="false()">generic: <sch:value-of select="@n"/> in <sch:name/></sch:assert></sch:rule>
      </sch:pattern>
    </sch:schema>
    """;
var engine = CompiledRuleSet.Load(new MemoryStream(Encoding.UTF8.GetBytes(firstMatch)), "first-match", "T", TimeSpan.FromSeconds(1));
var doc = new System.Xml.XPath.XPathDocument(XmlReader.Create(new StringReader("<r><item special='1' n='a'/><item n='b'/></r>")));
var run = engine.Run(doc.CreateNavigator(), 100);
t.Check("each node is handled by the first matching rule only", run.Findings.Count == 2
    && run.Findings[0].Message == "special" && run.Findings[1].Message == "generic: b in item", string.Join(" | ", run.Findings.Select(f => f.Message)));

t.Check("unsupported functions are rejected at load time, not skipped",
    Throws<SchematronLoadException>(() => CompiledRuleSet.Load(new MemoryStream(Encoding.UTF8.GetBytes(
        """<sch:schema xmlns:sch="http://purl.oclc.org/dsdl/schematron"><sch:pattern><sch:rule context="a"><sch:assert test="tokenize(., ' ')">x</sch:assert></sch:rule></sch:pattern></sch:schema>""")),
        "bad", "T", TimeSpan.FromSeconds(1))));
t.Check("sch:let is rejected rather than ignored",
    Throws<SchematronLoadException>(() => CompiledRuleSet.Load(new MemoryStream(Encoding.UTF8.GetBytes(
        """<sch:schema xmlns:sch="http://purl.oclc.org/dsdl/schematron"><sch:pattern><sch:let name="x" value="1"/><sch:rule context="a"><sch:assert test="true()">x</sch:assert></sch:rule></sch:pattern></sch:schema>""")),
        "bad", "T", TimeSpan.FromSeconds(1))));
t.Check("union contexts are split outside predicates",
    MatchPattern.ToSelectExpression("a[b|c] | /d | e[@x='|']") == "//a[b|c] | /d | //e[@x='|']",
    MatchPattern.ToSelectExpression("a[b|c] | /d | e[@x='|']"));

// ------------------------------------------------------------------ reports
t.Section("Reports");
var svrl = SvrlWriter.Write(badCurrency);
var svrlDoc = new XmlDocument();
svrlDoc.LoadXml(svrl);
var ns = new XmlNamespaceManager(svrlDoc.NameTable);
ns.AddNamespace("svrl", SvrlWriter.SvrlNamespace);
t.Check("SVRL declares UTF-8", svrl.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", StringComparison.Ordinal), svrl[..50]);
t.Check("SVRL is well-formed with one failed-assert", svrlDoc.SelectNodes("//svrl:failed-assert", ns)?.Count == 1);
t.Check("SVRL lists every active pattern", svrlDoc.SelectNodes("//svrl:active-pattern", ns)?.Count == 9);
var envelopeSvrl = new XmlDocument();
envelopeSvrl.LoadXml(SvrlWriter.Write(envelope));
t.Check("SVRL for an envelope wraps envelope and payload reports",
    envelopeSvrl.DocumentElement?.LocalName == "validation" && envelopeSvrl.GetElementsByTagName("svrl:schematron-output").Count == 2);
var json = JsonSerializer.Serialize(badCurrency, ReportJson.Options);
t.Check("JSON uses camelCase and string enums",
    json.Contains("\"valid\":false", StringComparison.Ordinal) && json.Contains("\"severity\":\"error\"", StringComparison.Ordinal)
    && json.Contains("\"stage\":\"businessRules\"", StringComparison.Ordinal), json[..Math.Min(200, json.Length)]);

// ------------------------------------------------------------------ XSD stage
t.Section("XSD stage");
var schemaDir = Directory.CreateTempSubdirectory("dbna-xsd-");
try
{
    File.WriteAllText(Path.Combine(schemaDir.FullName, "test.xsd"), """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2" elementFormDefault="qualified">
          <xs:element name="CreditNote"><xs:complexType><xs:sequence><xs:element name="Only" type="xs:string"/></xs:sequence></xs:complexType></xs:element>
        </xs:schema>
        """);
    var schemas = new XsdSchemaProvider(schemaDir.FullName, new Dictionary<string, string> { [DocumentProfiles.UblCreditNote] = "test.xsd" });
    var withXsd = new DbnaValidator(catalog, schemas).Validate(Encoding.UTF8.GetBytes(Read("credit-note-core.xml")));
    var schemaStage = withXsd.Checks.Single(c => c.Stage == ValidationStage.Schema);
    t.Check("configured XSD runs and reports structure errors with line numbers",
        schemaStage.Status == CheckStatus.Failed && withXsd.Findings.Any(f => f.Stage == ValidationStage.Schema && f.Line > 0), schemaStage.Detail);
    t.Check("XSD includes outside the schema directory are refused", Throws<XmlException>(() =>
    {
        var resolverType = typeof(XsdSchemaProvider).GetNestedType("DirectoryOnlyResolver", System.Reflection.BindingFlags.NonPublic)!;
        var resolver = (XmlResolver)Activator.CreateInstance(resolverType, schemaDir.FullName + Path.DirectorySeparatorChar)!;
        try
        {
            resolver.GetEntity(new Uri("file:///etc/passwd"), null, typeof(Stream));
        }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }));
}
finally
{
    schemaDir.Delete(recursive: true);
}

return t.Finish();

static string Describe(ValidationReport r) =>
    $"{r.Status}; " + string.Join("; ", r.Findings.Take(4).Select(f => $"[{f.Severity}/{f.Stage}] {f.Message}"));

static bool Throws<TException>(Action action) where TException : Exception
{
    try
    {
        action();
        return false;
    }
    catch (TException)
    {
        return true;
    }
}

internal sealed class TestRunner
{
    private int _passed;
    private readonly List<string> _failures = [];

    public void Section(string name) => Console.WriteLine($"\n== {name}");

    public void Check(string name, bool condition, string? detail = null)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  PASS  {name}");
        }
        else
        {
            _failures.Add(name);
            Console.WriteLine($"  FAIL  {name}{(detail is null ? string.Empty : $"\n        {detail}")}");
        }
    }

    public int Finish()
    {
        Console.WriteLine($"\n{_passed} passed, {_failures.Count} failed");
        return _failures.Count == 0 ? 0 : 1;
    }
}
