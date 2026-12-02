using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using DBNAlliance.Validation.Schematron;

namespace DBNAlliance.Validation.Reports;

/// <summary>JSON settings used for reports everywhere (API, CLI, tests).</summary>
public static class ReportJson
{
    /// <summary>camelCase names, enums as camelCase strings, nulls omitted.</summary>
    public static JsonSerializerOptions Options { get; } = Create(indented: false);

    /// <summary>Same as <see cref="Options"/>, indented for people to read.</summary>
    public static JsonSerializerOptions Indented { get; } = Create(indented: true);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = indented,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }
}

/// <summary>
/// Writes a report as SVRL, the standard Schematron Validation Report Language, so results can be
/// compared with any other Schematron processor. Findings from the other stages (XML, detection,
/// XSD) are added as <c>dbna:finding</c> elements in a separate namespace, which SVRL tools ignore.
/// For an XHE envelope, the envelope and each payload get their own SVRL report inside a
/// <c>dbna:validation</c> wrapper.
/// </summary>
public static class SvrlWriter
{
    /// <summary>The SVRL namespace.</summary>
    public const string SvrlNamespace = "http://purl.oclc.org/dsdl/svrl";

    /// <summary>Namespace for this validator's extensions.</summary>
    public const string ExtensionNamespace = "urn:dbnalliance:validator:1";

    /// <summary>Writes the report as an SVRL document.</summary>
    public static string Write(ValidationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var output = new Utf8StringWriter();
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings { Indent = true }))
        {
            writer.WriteStartDocument();
            if (report.Payloads.Count > 0)
            {
                writer.WriteStartElement("dbna", "validation", ExtensionNamespace);
                writer.WriteAttributeString("xmlns", "svrl", null, SvrlNamespace);
                writer.WriteAttributeString("status", report.Status.ToString().ToLowerInvariant());
                WriteOutput(writer, report, "envelope");
                for (var i = 0; i < report.Payloads.Count; i++)
                {
                    WriteOutput(writer, report.Payloads[i], $"payload-{i + 1}");
                }

                writer.WriteEndElement();
            }
            else
            {
                WriteOutput(writer, report, null);
            }

            writer.WriteEndDocument();
        }

        return output.ToString();
    }

    /// <summary>A string writer that reports UTF-8, so the XML declaration says utf-8.</summary>
    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter()
            : base(System.Globalization.CultureInfo.InvariantCulture)
        {
        }

        public override Encoding Encoding => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    private static void WriteOutput(XmlWriter writer, ValidationReport report, string? part)
    {
        writer.WriteStartElement("svrl", "schematron-output", SvrlNamespace);
        writer.WriteAttributeString("xmlns", "dbna", null, ExtensionNamespace);
        writer.WriteAttributeString("title", report.Document.ProfileName ?? "DBNAlliance validation");
        writer.WriteAttributeString("schemaVersion", report.RulesSource.Commit);
        writer.WriteAttributeString("dbna", "status", ExtensionNamespace, report.Status.ToString().ToLowerInvariant());
        if (part is not null)
        {
            writer.WriteAttributeString("dbna", "part", ExtensionNamespace, part);
        }

        foreach (var finding in report.Findings.Where(f => f.Stage != ValidationStage.BusinessRules))
        {
            writer.WriteStartElement("dbna", "finding", ExtensionNamespace);
            writer.WriteAttributeString("stage", JsonNamingPolicy.CamelCase.ConvertName(finding.Stage.ToString()));
            writer.WriteAttributeString("severity", finding.Severity.ToString().ToLowerInvariant());
            if (finding.Line is { } line)
            {
                writer.WriteAttributeString("line", line.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            writer.WriteString(finding.Message);
            writer.WriteEndElement();
        }

        foreach (var e in report.SchematronRun?.Events ?? [])
        {
            switch (e)
            {
                case SvrlEvent.ActivePattern pattern:
                    writer.WriteStartElement("svrl", "active-pattern", SvrlNamespace);
                    writer.WriteAttributeString("id", pattern.Id);
                    writer.WriteEndElement();
                    break;
                case SvrlEvent.FiredRule rule:
                    writer.WriteStartElement("svrl", "fired-rule", SvrlNamespace);
                    writer.WriteAttributeString("context", rule.Context);
                    if (rule.Id is not null)
                    {
                        writer.WriteAttributeString("id", rule.Id);
                    }

                    writer.WriteEndElement();
                    break;
                case SvrlEvent.Fired fired:
                    writer.WriteStartElement("svrl", fired.Kind == AssertionKind.Assert ? "failed-assert" : "successful-report", SvrlNamespace);
                    writer.WriteAttributeString("id", fired.Id);
                    writer.WriteAttributeString("test", fired.Test);
                    writer.WriteAttributeString("location", fired.Location);
                    if (fired.Flag is not null)
                    {
                        writer.WriteAttributeString("flag", fired.Flag);
                    }

                    writer.WriteElementString("svrl", "text", SvrlNamespace, fired.Text);
                    writer.WriteEndElement();
                    break;
            }
        }

        writer.WriteEndElement();
    }
}
