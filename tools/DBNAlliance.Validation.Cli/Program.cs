using System.Text.Json;
using DBNAlliance.Validation;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Schemas;

// dbna-validate: validate DBNAlliance documents from the command line.
// Exit codes: 0 = all valid, 1 = at least one invalid, 2 = usage or file error.

const string Usage = """
    Usage: dbna-validate [options] <file.xml> [more files...]

    Options:
      --profile <id>      Validate as this profile instead of detecting it (see --list)
      --format <f>        text (default), json or svrl
      --schemas <dir>     Folder with XSDs (for example the OASIS UBL 2.3 package) to enable XSD validation
      --rules <dir>       Folder with newer DBNAlliance .sch files to use instead of the built-in copies
      --strict            Also treat a skipped stage (for example no XSD configured) as a failure
      --list              List supported profiles and exit
      -h, --help          Show this help

    Exit codes: 0 all valid, 1 at least one invalid, 2 usage or file error.
    """;

string? profile = null, format = "text", schemas = null, rules = null;
var strict = false;
var files = new List<string>();

for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "-h" or "--help":
            Console.WriteLine(Usage);
            return 0;
        case "--list":
            foreach (var p in DocumentProfiles.All)
            {
                Console.WriteLine($"{p.Id,-38} {p.Name}{(p.RuleSetFile is null ? "  (no published business rules)" : string.Empty)}");
            }

            return 0;
        case "--strict":
            strict = true;
            break;
        case "--profile" or "--format" or "--schemas" or "--rules" when i + 1 < args.Length:
            var value = args[++i];
            switch (args[i - 1])
            {
                case "--profile": profile = value; break;
                case "--format": format = value.ToLowerInvariant(); break;
                case "--schemas": schemas = value; break;
                default: rules = value; break;
            }

            break;
        case var option when option.StartsWith('-'):
            Console.Error.WriteLine($"Unknown or incomplete option '{option}'.\n\n{Usage}");
            return 2;
        default:
            files.Add(args[i]);
            break;
    }
}

if (files.Count == 0 || format is not ("text" or "json" or "svrl"))
{
    Console.Error.WriteLine(Usage);
    return 2;
}

DbnaValidator validator;
try
{
    validator = new DbnaValidator(new RuleSetCatalog(rules), new XsdSchemaProvider(schemas));
}
catch (Exception ex) when (ex is DBNAlliance.Validation.Schematron.SchematronLoadException or IOException)
{
    Console.Error.WriteLine($"Could not load rules: {ex.Message}");
    return 2;
}

var exitCode = 0;
foreach (var file in files)
{
    if (!File.Exists(file))
    {
        Console.Error.WriteLine($"{file}: file not found");
        exitCode = 2;
        continue;
    }

    ValidationReport report;
    try
    {
        await using var stream = File.OpenRead(file);
        report = await validator.ValidateAsync(stream, profile);
    }
    catch (UnknownProfileException ex)
    {
        Console.Error.WriteLine(ex.Message + " Run with --list to see them.");
        return 2;
    }

    var failed = !report.Valid || (strict && !report.Complete);
    if (failed && exitCode == 0)
    {
        exitCode = 1;
    }

    switch (format)
    {
        case "json":
            Console.WriteLine(JsonSerializer.Serialize(report, ReportJson.Indented));
            break;
        case "svrl":
            Console.WriteLine(SvrlWriter.Write(report));
            break;
        default:
            PrintText(file, report);
            break;
    }
}

return exitCode;

static void PrintText(string file, ValidationReport report, string indent = "")
{
    var verdict = report.Valid ? (report.Complete ? "VALID" : "VALID (some checks skipped)") : "INVALID";
    Console.WriteLine($"{indent}{file}: {verdict}  [{report.Document.ProfileName ?? "unknown type"}]");

    foreach (var check in report.Checks)
    {
        var detail = check.Detail is null ? string.Empty : $" - {check.Detail}";
        Console.WriteLine($"{indent}  {check.Stage,-14} {check.Status}{detail}");
    }

    foreach (var f in report.Findings)
    {
        var where = f.Line is null ? f.Location : $"line {f.Line}:{f.Column} {f.Location}";
        Console.WriteLine($"{indent}  {f.Severity.ToString().ToUpperInvariant(),-11} {f.RuleId ?? f.Stage.ToString()}: {f.Message}");
        if (where is not null)
        {
            Console.WriteLine($"{indent}              at {where}");
        }
    }

    for (var i = 0; i < report.Payloads.Count; i++)
    {
        PrintText($"payload {i + 1}", report.Payloads[i], indent + "  ");
    }
}
