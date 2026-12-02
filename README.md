# DBNAlliance Document Validator

Open-source .NET 8 validator for [DBNAlliance](https://dbnalliance.org) documents. It checks a
document against the **official DBNAlliance business rules**, running the Schematron files
DBNAlliance publishes directly, and optionally against the UBL 2.3 XML Schemas. Use it as a web
page, a REST API with Scalar documentation, a command-line tool or a .NET library.

> **Status: pre-release (0.1).** The DBNAlliance
> [published documents](https://github.com/dbnalliance/published-documents) are authoritative. If this
> validator and a specification disagree, the specification is right. Please open an issue.

## What it validates

| Document | Profile ID | Business rules |
| --- | --- | --- |
| UBL 2.3 Core Invoice | `dbna-core-invoice-1.0` | DBNA Core Invoice Profile 1.0 Minimum |
| UBL 2.3 Extended Invoice, embedded attachments | `dbna-extended-invoice-embedded-1.0` | DBNA Extended Invoice Profile 1.0 Embedded Minimum |
| UBL 2.3 Extended Invoice, envelope attachments | `dbna-extended-invoice-envelope-1.0` | DBNA Extended Invoice Profile 1.0 Envelope Minimum |
| UBL 2.3 Credit Note | `dbna-credit-note-1.0` | DBNA Credit Note Profile 1.0 Minimum |
| **XHE 1.0 envelope**, plus each payload inside it | `dbna-xhe-1.0` | DBNA_XHE |
| ISO 20022 remittance advice (remt.001.001.05) | `dbna-remittance-advice-1.2` (default), `dbna-remittance-advice-1.0` | remt.001.001.05 DBNAlliance v1.2 / v1.0 |
| Message Level Response, Receipt Acknowledgement, Invoice Status, Invoice Status Request | `dbna-message-level-response-1.0`, … | None published. Detection and XSD only. |

The document type is detected from the root element and `CustomizationID`. Pass `profile` to choose
it yourself.

## Try it

```bash
git clone https://github.com/dbnalliance/dbnalliance-validator.git && cd dbnalliance-validator
dotnet run --project src/DBNAlliance.Validation.Api      # http://localhost:5090
```

Open <http://localhost:5090> to upload a file, or <http://localhost:5090/docs> for the API reference.

![Upload page validating an XHE envelope and its invoice payload](docs/upload-page.png)

With Docker:

```bash
docker build -t dbnalliance/validator .
docker run --rm -p 8080:8080 dbnalliance/validator     # http://localhost:8080
```

## API

| Method | Path | Purpose |
| --- | --- | --- |
| `POST` | `/api/v1/validate` | Validate one document |
| `GET` | `/api/v1/profiles` | Supported document types |
| `GET` | `/api/v1/profiles/{id}` | A document type and every rule it applies |
| `GET` | `/api/v1/about` | Version, exact rules commit, XSD status |
| `GET` | `/health/live`, `/health/ready` | Liveness and readiness |
| `GET` | `/openapi/v1.json`, `/docs` | OpenAPI document and the API reference page (Scalar); `/scalar` redirects to `/docs` |

Send the XML as the body, or as a multipart upload in a field named `file`:

```bash
curl -H "Content-Type: application/xml" --data-binary @invoice.xml http://localhost:5090/api/v1/validate
curl -F file=@invoice.xml http://localhost:5090/api/v1/validate
curl -H "Content-Type: application/xml" --data-binary @invoice.xml "http://localhost:5090/api/v1/validate?format=svrl"
```

The response is always a report with HTTP 200, whether the document is valid or not. Check `valid`
in the body, or the `X-DBNA-Validation: valid|invalid` header. Errors in the request itself get
problem details: 400 (unknown profile or format, missing file), 413 (too large), 415 (not XML) and
429 (rate limit).

```json
{
  "valid": false,
  "status": "invalid",
  "complete": false,
  "document": {
    "rootElement": "Invoice",
    "customizationId": "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2::Invoice##DBNAlliance-1.0-data-Core",
    "profileId": "dbna-core-invoice-1.0",
    "profileName": "Core Invoice",
    "detectedBy": "customizationId"
  },
  "checks": [
    { "stage": "xml", "status": "passed" },
    { "stage": "detection", "status": "passed", "detail": "Core Invoice (Profile for Core Invoice v1.1)" },
    { "stage": "schema", "status": "skipped", "detail": "XSD validation is not configured." },
    { "stage": "businessRules", "status": "failed", "detail": "DBNA Core Invoice Profile 1.0 Minimum", "rulesEvaluated": 12 }
  ],
  "summary": { "fatal": 0, "errors": 1, "warnings": 0, "information": 0 },
  "findings": [
    {
      "severity": "error",
      "stage": "businessRules",
      "ruleId": "CORE-INV-P04-A01",
      "message": "cbc:DocumentCurrencyCode MUST reflect values from ISO 4217 Currency Codes'",
      "location": "/Invoice[1]/cbc:DocumentCurrencyCode[1]",
      "line": 18,
      "column": 6,
      "context": "cbc:DocumentCurrencyCode[1]",
      "test": "((not(contains(normalize-space(.), ' ')) and contains(' AED AFN …"
    }
  ],
  "payloads": [],
  "rulesSource": { "repository": "https://github.com/dbnalliance/published-documents", "commit": "c262cce5…", "commitDate": "2025-11-07" },
  "durationMs": 3
}
```

`complete` is `false` when a stage was skipped, most often because no XSD is configured, so a
`valid` result then covers only the stages listed as passed.

## Command line

```bash
dotnet run --project tools/DBNAlliance.Validation.Cli -- invoice.xml envelope.xml
dotnet run --project tools/DBNAlliance.Validation.Cli -- --format json --strict invoice.xml
dotnet run --project tools/DBNAlliance.Validation.Cli -- --list
```

Exit codes: `0` all valid, `1` at least one invalid (or, with `--strict`, a stage skipped), `2` usage
or file error, so it drops straight into CI pipelines.

## Library

```csharp
using DBNAlliance.Validation;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Schemas;

var validator = new DbnaValidator(new RuleSetCatalog(), new XsdSchemaProvider("schemas"));
await using var file = File.OpenRead("invoice.xml");
var report = await validator.ValidateAsync(file);

foreach (var finding in report.Findings)
{
    Console.WriteLine($"{finding.Severity} {finding.RuleId}: {finding.Message} (line {finding.Line})");
}
```

Create one `DbnaValidator` and reuse it. It is thread-safe, and rules are compiled once.

## How the business rules are run

DBNAlliance publishes its rules as Schematron (`queryBinding="xslt2"`). Instead of copying the rules
into C#, which would drift from the official files, the validator **runs the published `.sch` files
directly**:

- Each rule context and test is compiled once, at startup, with .NET's XPath engine. The rules use
  XPath 1.0 plus one XPath 2.0 function, `matches()`, in the remittance advice rules. That function
  is provided, along with `exists()`, `empty()`, `lower-case()`, `upper-case()` and `ends-with()`.
  This needs no Java, XSLT 2.0 processor or commercial library.
- **It fails closed.** A rule that uses an unsupported function or construct (for example `sch:let`
  or abstract patterns) stops the rule set from loading at startup; it is never silently skipped. A
  rule that errors while running makes the document invalid.
- Schematron semantics are respected: within a pattern, each node is handled by the first rule
  whose context matches. `flag` and `role` set the severity; a failed assertion without one is an
  error.
- Messages are DBNAlliance's own text. Assertions without an `id` get stable IDs such as
  `CORE-INV-P04-A01` (pattern 4, assertion 1); the remittance rules keep their official IDs.

The rule files are embedded, pinned to a commit of `dbnalliance/published-documents` recorded in
[`Rules/SOURCE.json`](src/DBNAlliance.Validation/Rules/SOURCE.json). To update them:

```bash
./scripts/sync-rules.sh            # latest commit
./scripts/sync-rules.sh <commit>   # a specific commit
```

To use newer rules without rebuilding, set `Validator:RulesDirectory` to a folder with the new `.sch`
files. Files found there replace the embedded copies of the same name.

## XSD validation (optional)

The OASIS UBL 2.3 schemas are not bundled. Download them once:

```bash
./scripts/fetch-ubl-xsd.sh schemas          # creates schemas/UBL-2.3/xsd/...
```

Then set `Validator:SchemaDirectory` to `schemas` (or pass `--schemas schemas` to the CLI). XHE and
ISO 20022 schemas can be added with `Validator:SchemaFiles`, mapping a namespace to a file inside
the schema directory. Schemas are read only from that directory: includes and imports that point
anywhere else are refused, and nothing is downloaded at run time. Without schemas, the XSD stage is
reported as `skipped`, never as passed.

## Configuration

All settings are in the `Validator` section (`appsettings.json`, or environment variables such as
`Validator__SchemaDirectory`).

| Setting | Default | Meaning |
| --- | --- | --- |
| `MaxDocumentBytes` | 10 MB | Largest accepted document |
| `MaxFindings` | 500 | Findings returned per document; the report says when it was truncated |
| `RulesDirectory` | empty | Folder of `.sch` files that override the embedded rules |
| `SchemaDirectory` | empty | Folder of XSDs; empty turns XSD validation off |
| `SchemaFiles` | UBL 2.3 defaults | Namespace to XSD file mappings |
| `RateLimitPermits` / `RateLimitWindowSeconds` | 60 / 60 | Validations per client IP per window |
| `AllowedOrigins` | none | Browser origins allowed to call the API (for example an embed on dbnalliance.org) |
| `TrustForwardedHeaders` | false | Set only behind a trusted reverse proxy, so rate limiting sees real client IPs |

## Security

The validator handles untrusted XML from the internet:

- DTDs are refused, which blocks external entity (XXE) and entity expansion attacks. No external
  resources are ever fetched.
- Request size, document size, findings and envelope payloads are capped. Regular expressions in
  rules have a timeout.
- Rate limiting per client IP; strict content security policy and security headers on the upload
  page; all report values are rendered as text, never as HTML.
- Documents are validated in memory and never stored or logged.

Report vulnerabilities privately as described in [SECURITY.md](SECURITY.md).

## Building

Runs on .NET 8. Building needs the .NET 8 SDK (each project) or a .NET 9.0.200+ SDK / Visual Studio 2022
17.13+ to open the `DBNAlliance.Validator.slnx` solution file.

```bash
dotnet build -c Release
dotnet run --project tests/DBNAlliance.Validation.Tests -c Release     # 64 checks; exit code 0 when all pass
```

The API uses three NuGet packages, `Swashbuckle.AspNetCore.Swagger`, `Swashbuckle.AspNetCore.SwaggerGen`
(the OpenAPI document; ASP.NET Core 8 has no built-in generator) and `Scalar.AspNetCore` 2.x (the last line
that supports .NET 8), for `/openapi` and `/docs`. Where NuGet is unreachable, build with
`-p:EnableApiDocs=false`. Everything else works the same, without those two endpoints.

```
src/DBNAlliance.Validation/        Library: Schematron engine, profiles, XSD, reports (no dependencies)
src/DBNAlliance.Validation.Api/    ASP.NET Core minimal API, upload page, OpenAPI + Scalar
tools/DBNAlliance.Validation.Cli/  dbna-validate command-line tool
tests/DBNAlliance.Validation.Tests/ Self-contained test runner and test documents
scripts/                           Rule sync and UBL schema download
```

## Notes on the official rules

Running the published rules exactly as written turned up some behavior worth raising with the
DBNAlliance Technical Committee. The validator reports the rules as published and does not patch
them. The test suite pins this behavior, so a rules update that changes it will be noticed.

- **Credit note unit codes are not checked.** The Credit Note rules test `cbc:InvoicedQuantity/@unitCode`,
  but credit note lines use `cbc:CreditedQuantity`, so an invalid unit code on a credit note passes.
- **Two remittance rules contradict each other.** Rule `remt.001-009-001` requires every `Cd` element
  to sit inside `RfrdDocInf/Tp/CdOrPrtry`. Code elements elsewhere, such as `TaxAmt/Tp/Cd`, which rule
  `remt.001-025-001` validates against its own code list, are therefore always rejected as fatal.
- **Some messages do not match their rule.** The `UBLVersionID` rule's message refers to
  `cbc:ProfileID`; the organization scheme code rule (`//qdt:SchmeNm/qdt:Cd`) reports a country code
  message; several messages end with a stray apostrophe.

## License

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).

The Schematron rules in `src/DBNAlliance.Validation/Rules` are the work product of the Digital
Business Networks Alliance, republished unmodified with attribution. Their inclusion does not imply
that DBNAlliance sponsors, endorses or recommends this software.

Originally developed by Muhammad Rizwan Zahid (Blue Olive LLC) and contributed to the DBNAlliance
community.
