using System.Collections.Concurrent;
using System.Xml;
using System.Xml.Schema;
using DBNAlliance.Validation.Profiles;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Xml;

namespace DBNAlliance.Validation.Schemas;

/// <summary>
/// Optional XML Schema (XSD) validation. The OASIS UBL 2.3 schemas (and, if wanted, the XHE and
/// ISO 20022 schemas) are read from a local directory; nothing is downloaded at run time, and
/// schema includes can only resolve to files inside that directory.
/// </summary>
public sealed class XsdSchemaProvider
{
    /// <summary>
    /// Default location of each main schema, relative to the schema directory. The UBL paths match
    /// the layout of the official OASIS UBL 2.3 package extracted into a folder named <c>UBL-2.3</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, string> DefaultSchemaFiles { get; } = new Dictionary<string, string>
    {
        [DocumentProfiles.UblInvoice] = "UBL-2.3/xsd/maindoc/UBL-Invoice-2.3.xsd",
        [DocumentProfiles.UblCreditNote] = "UBL-2.3/xsd/maindoc/UBL-CreditNote-2.3.xsd",
        [DocumentProfiles.UblApplicationResponse] = "UBL-2.3/xsd/maindoc/UBL-ApplicationResponse-2.3.xsd",
        [DocumentProfiles.UblDocumentStatus] = "UBL-2.3/xsd/maindoc/UBL-DocumentStatus-2.3.xsd",
        [DocumentProfiles.UblDocumentStatusRequest] = "UBL-2.3/xsd/maindoc/UBL-DocumentStatusRequest-2.3.xsd",
    };

    private readonly string? _directory;
    private readonly IReadOnlyDictionary<string, string> _files;
    private readonly ConcurrentDictionary<string, Lazy<SchemaLoad>> _cache = new(StringComparer.Ordinal);

    /// <summary>Creates a provider.</summary>
    /// <param name="directory">Directory holding the schemas, or <c>null</c> to turn XSD validation off.</param>
    /// <param name="schemaFiles">Namespace to schema file mapping. Defaults to <see cref="DefaultSchemaFiles"/>; entries given here are added to or replace the defaults.</param>
    public XsdSchemaProvider(string? directory, IReadOnlyDictionary<string, string>? schemaFiles = null)
    {
        _directory = string.IsNullOrWhiteSpace(directory)
            ? null
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        var files = new Dictionary<string, string>(DefaultSchemaFiles, StringComparer.Ordinal);
        foreach (var (ns, file) in schemaFiles ?? new Dictionary<string, string>())
        {
            files[ns] = file;
        }

        _files = files;
    }

    /// <summary>A provider with XSD validation turned off.</summary>
    public static XsdSchemaProvider Disabled { get; } = new(null);

    /// <summary><c>true</c> when a schema directory is configured.</summary>
    public bool IsConfigured => _directory is not null;

    /// <summary>Namespaces for which a schema file is present and loads without errors.</summary>
    public IEnumerable<string> AvailableNamespaces =>
        _files.Keys.Where(ns => Get(ns) is { Set: not null });

    /// <summary>Validates a document against the schema for its root namespace.</summary>
    internal StageResult Validate(ReadOnlyMemory<byte> document, string rootNamespace, long maxCharacters,
        List<Finding> findings, int maxFindings)
    {
        if (_directory is null)
        {
            return new StageResult
            {
                Stage = ValidationStage.Schema,
                Status = CheckStatus.Skipped,
                Detail = "XSD validation is not configured.",
            };
        }

        if (!_files.ContainsKey(rootNamespace))
        {
            return new StageResult
            {
                Stage = ValidationStage.Schema,
                Status = CheckStatus.Skipped,
                Detail = $"No XSD is mapped for namespace {rootNamespace}.",
            };
        }

        var load = Get(rootNamespace);
        if (load.Set is null)
        {
            return new StageResult
            {
                Stage = ValidationStage.Schema,
                Status = CheckStatus.Skipped,
                Detail = load.Problem,
            };
        }

        var errors = 0;
        var settings = SecureXml.ReaderSettings(maxCharacters);
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = load.Set;
        // Never trust schema locations given by the document itself.
        settings.ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, e) =>
        {
            var severity = e.Severity == XmlSeverityType.Error ? Severity.Error : Severity.Warning;
            if (severity == Severity.Error)
            {
                errors++;
            }

            if (findings.Count < maxFindings)
            {
                findings.Add(new Finding
                {
                    Severity = severity,
                    Stage = ValidationStage.Schema,
                    Message = e.Message,
                    Line = e.Exception?.LineNumber > 0 ? e.Exception.LineNumber : null,
                    Column = e.Exception?.LinePosition > 0 ? e.Exception.LinePosition : null,
                });
            }
        };

        using (var stream = new MemoryStream(document.ToArray(), writable: false))
        using (var reader = XmlReader.Create(stream, settings))
        {
            while (reader.Read())
            {
            }
        }

        return new StageResult
        {
            Stage = ValidationStage.Schema,
            Status = errors == 0 ? CheckStatus.Passed : CheckStatus.Failed,
            Detail = _files[rootNamespace],
        };
    }

    private SchemaLoad Get(string ns) =>
        _cache.GetOrAdd(ns, key => new Lazy<SchemaLoad>(() => LoadSchema(key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private SchemaLoad LoadSchema(string ns)
    {
        if (_directory is null || !_files.TryGetValue(ns, out var relative))
        {
            return new SchemaLoad(null, "No schema configured.");
        }

        var path = Path.GetFullPath(Path.Combine(_directory, relative));
        if (!path.StartsWith(_directory, StringComparison.Ordinal) || !File.Exists(path))
        {
            return new SchemaLoad(null, $"Schema file '{relative}' was not found in the schema directory.");
        }

        try
        {
            var set = new XmlSchemaSet { XmlResolver = new DirectoryOnlyResolver(_directory) };
            using (var reader = XmlReader.Create(path, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = new DirectoryOnlyResolver(_directory),
            }))
            {
                set.Add(ns, reader);
            }

            set.Compile();
            return new SchemaLoad(set, null);
        }
        catch (Exception ex) when (ex is XmlSchemaException or XmlException or IOException or UnauthorizedAccessException)
        {
            return new SchemaLoad(null, $"Schema '{relative}' could not be loaded: {ex.Message}");
        }
    }

    private sealed record SchemaLoad(XmlSchemaSet? Set, string? Problem);

    /// <summary>Resolves schema includes and imports only to files under the schema directory.</summary>
    private sealed class DirectoryOnlyResolver(string root) : XmlUrlResolver
    {
        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            if (!absoluteUri.IsFile)
            {
                throw new XmlException($"Refusing to fetch '{absoluteUri}': only local schema files are allowed.");
            }

            var path = Path.GetFullPath(absoluteUri.LocalPath);
            if (!path.StartsWith(root, StringComparison.Ordinal))
            {
                throw new XmlException($"Refusing to read '{path}': outside the schema directory.");
            }

            return base.GetEntity(absoluteUri, role, ofObjectToReturn);
        }
    }
}
