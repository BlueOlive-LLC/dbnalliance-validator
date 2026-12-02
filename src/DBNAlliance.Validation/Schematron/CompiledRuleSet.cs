using System.Text;
using System.Text.RegularExpressions;
using System.Xml.XPath;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Xml;

namespace DBNAlliance.Validation.Schematron;

/// <summary>
/// A Schematron schema with every expression compiled and checked. Compiling happens once, at
/// startup; each validation works on clones of the compiled expressions, because a compiled
/// XPath expression is not safe to evaluate on two threads at once.
/// </summary>
public sealed class CompiledRuleSet
{
    private readonly IReadOnlyList<CompiledPattern> _patterns;

    private CompiledRuleSet(string name, string ruleIdPrefix, SchematronSchema schema, IReadOnlyList<CompiledPattern> patterns)
    {
        Name = name;
        RuleIdPrefix = ruleIdPrefix;
        Title = schema.Title;
        QueryBinding = schema.QueryBinding;
        Namespaces = schema.Namespaces;
        _patterns = patterns;
        AssertionCount = patterns.Sum(p => p.Rules.Sum(r => r.Assertions.Count));
        Rules = patterns
            .SelectMany(p => p.Rules.SelectMany(r => r.Assertions.Select(a => new RuleDescription(
                a.RuleId, p.Id, r.Context, a.TestText, a.Kind.ToString().ToLowerInvariant(), a.Severity, a.MessageTemplate))))
            .ToList();
    }

    /// <summary>The rule set's name, normally the .sch file name without extension.</summary>
    public string Name { get; }

    /// <summary>Prefix used to build rule IDs for assertions that have no <c>id</c> of their own.</summary>
    public string RuleIdPrefix { get; }

    /// <summary>The schema's <c>sch:title</c>, if any.</summary>
    public string? Title { get; }

    /// <summary>The declared query binding (DBNAlliance uses <c>xslt2</c>).</summary>
    public string QueryBinding { get; }

    /// <summary>Namespace prefixes declared by the schema.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Namespaces { get; }

    /// <summary>Total number of assertions and reports.</summary>
    public int AssertionCount { get; }

    /// <summary>Every rule, for documentation and the <c>/profiles/{id}</c> endpoint.</summary>
    public IReadOnlyList<RuleDescription> Rules { get; }

    /// <summary>Parses and compiles a Schematron file. Throws <see cref="SchematronLoadException"/> on any problem.</summary>
    public static CompiledRuleSet Load(Stream schematron, string name, string ruleIdPrefix, TimeSpan regexTimeout)
    {
        var schema = SchematronParser.Parse(schematron, name);
        var context = new XPathFunctionContext(schema.Namespaces, regexTimeout);

        var patterns = new List<CompiledPattern>();
        foreach (var pattern in schema.Patterns)
        {
            var patternId = pattern.Id ?? $"P{pattern.Index:00}";
            var rules = new List<CompiledRule>();
            var assertionIndex = 0;

            foreach (var rule in pattern.Rules)
            {
                var select = Compile(MatchPattern.ToSelectExpression(rule.Context), context, name, $"rule context '{rule.Context}'");
                var assertions = new List<CompiledAssertion>();

                foreach (var assertion in rule.Assertions)
                {
                    assertionIndex++;
                    var ruleId = assertion.Id ?? $"{ruleIdPrefix}-{patternId}-A{assertionIndex:00}";
                    var test = Compile($"boolean({assertion.Test})", context, name, $"test '{assertion.Test}'");
                    var message = assertion.Message
                        .Select(part => part switch
                        {
                            ValueOfPart v => new CompiledMessagePart(null, Compile($"string({v.Select})", context, name, $"value-of '{v.Select}'"), false),
                            NamePart n => new CompiledMessagePart(null, n.Path is null ? null : Compile(n.Path, context, name, $"name '{n.Path}'"), true),
                            TextPart t => new CompiledMessagePart(t.Text, null, false),
                            _ => throw new SchematronLoadException($"{name}: unknown message part."),
                        })
                        .ToList();

                    var severity = SeverityOf(assertion.Flag ?? assertion.Role ?? rule.Flag ?? rule.Role, assertion.Kind);
                    assertions.Add(new CompiledAssertion(ruleId, assertion.Kind, assertion.Test, test, severity,
                        assertion.Flag ?? rule.Flag, message, Template(assertion.Message)));
                }

                rules.Add(new CompiledRule(rule.Context, rule.Id, select, assertions));
            }

            patterns.Add(new CompiledPattern(patternId, rules));
        }

        return new CompiledRuleSet(name, ruleIdPrefix, schema, patterns);
    }

    /// <summary>Runs every pattern against the document.</summary>
    internal SchematronRun Run(XPathNavigator document, int maxFindings)
    {
        var findings = new List<Finding>();
        var events = new List<SvrlEvent>();
        var truncated = false;
        var evaluated = 0;

        foreach (var pattern in _patterns)
        {
            events.Add(new SvrlEvent.ActivePattern(pattern.Id));

            // A node is handled by the first rule in the pattern that matches it.
            var handled = pattern.Rules.Count > 1 ? new HashSet<string>(StringComparer.Ordinal) : null;

            foreach (var rule in pattern.Rules)
            {
                XPathNodeIterator nodes;
                try
                {
                    nodes = document.Select(rule.Select.Clone());
                }
                catch (Exception ex) when (ex is XPathException or RegexMatchTimeoutException)
                {
                    findings.Add(EvaluationFailure(rule.Context, null, ex));
                    continue;
                }

                foreach (XPathNavigator node in nodes)
                {
                    if (handled is not null && !handled.Add(NodeLocation.Key(node)))
                    {
                        continue;
                    }

                    var location = NodeLocation.Path(node);
                    events.Add(new SvrlEvent.FiredRule(rule.Context, rule.Id));

                    foreach (var assertion in rule.Assertions)
                    {
                        evaluated++;
                        bool result;
                        try
                        {
                            result = (bool)node.Evaluate(assertion.Test.Clone());
                        }
                        catch (Exception ex) when (ex is XPathException or RegexMatchTimeoutException or InvalidCastException)
                        {
                            AddFinding(EvaluationFailure(rule.Context, assertion, ex, node, location));
                            continue;
                        }

                        var fires = assertion.Kind == AssertionKind.Assert ? !result : result;
                        if (!fires)
                        {
                            continue;
                        }

                        var message = BuildMessage(assertion, node);
                        var (line, column) = NodeLocation.Position(node);
                        events.Add(new SvrlEvent.Fired(assertion.Kind, assertion.RuleId, assertion.Flag, assertion.TestText, location, message));
                        AddFinding(new Finding
                        {
                            Severity = assertion.Severity,
                            Stage = ValidationStage.BusinessRules,
                            RuleId = assertion.RuleId,
                            Message = message,
                            Location = location,
                            Line = line,
                            Column = column,
                            Context = rule.Context,
                            Test = assertion.TestText,
                        });
                    }
                }
            }
        }

        return new SchematronRun(Name, findings, events, evaluated, truncated);

        void AddFinding(Finding finding)
        {
            if (findings.Count < maxFindings)
            {
                findings.Add(finding);
            }
            else
            {
                truncated = true;
            }
        }
    }

    private static Finding EvaluationFailure(string context, CompiledAssertion? assertion, Exception ex,
        XPathNavigator? node = null, string? location = null)
    {
        var (line, column) = node is null ? (null, null) : NodeLocation.Position(node);
        return new Finding
        {
            // Fail closed: a rule that cannot be evaluated makes the document invalid.
            Severity = Severity.Error,
            Stage = ValidationStage.BusinessRules,
            RuleId = assertion?.RuleId,
            Message = $"The rule could not be evaluated: {ex.Message}",
            Location = location,
            Line = line,
            Column = column,
            Context = context,
            Test = assertion?.TestText,
        };
    }

    private static string BuildMessage(CompiledAssertion assertion, XPathNavigator node)
    {
        var builder = new StringBuilder();
        foreach (var part in assertion.Message)
        {
            if (part.Text is not null)
            {
                builder.Append(part.Text);
            }
            else if (part.IsName)
            {
                var target = part.Expression is null ? node : node.SelectSingleNode(part.Expression.Clone());
                builder.Append(target?.Name);
            }
            else if (part.Expression is not null)
            {
                builder.Append(XPathFunctionContext.ToXPathString(node.Evaluate(part.Expression.Clone())));
            }
        }

        return Normalize(builder.ToString());
    }

    private static string Template(IReadOnlyList<MessagePart> parts) => Normalize(string.Concat(parts.Select(p => p switch
    {
        TextPart t => t.Text,
        ValueOfPart v => $"{{{v.Select}}}",
        NamePart n => $"{{name({n.Path ?? "."})}}",
        _ => string.Empty,
    })));

    private static string Normalize(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static Severity SeverityOf(string? flagOrRole, AssertionKind kind) => flagOrRole?.Trim().ToLowerInvariant() switch
    {
        "fatal" => Severity.Fatal,
        "error" => Severity.Error,
        "warning" or "warn" => Severity.Warning,
        "info" or "information" or "informational" => Severity.Information,
        // DBNAlliance rules carry no flag; a failed assert means the document is invalid.
        _ => kind == AssertionKind.Assert ? Severity.Error : Severity.Warning,
    };

    private static XPathExpression Compile(string expression, XPathFunctionContext context, string name, string what)
    {
        try
        {
            return XPathExpression.Compile(expression, context);
        }
        catch (XPathException ex)
        {
            throw new SchematronLoadException($"{name}: cannot compile {what}: {ex.Message}", ex);
        }
    }

    private sealed record CompiledPattern(string Id, IReadOnlyList<CompiledRule> Rules);

    private sealed record CompiledRule(string Context, string? Id, XPathExpression Select, IReadOnlyList<CompiledAssertion> Assertions);

    private sealed record CompiledAssertion(
        string RuleId,
        AssertionKind Kind,
        string TestText,
        XPathExpression Test,
        Severity Severity,
        string? Flag,
        IReadOnlyList<CompiledMessagePart> Message,
        string MessageTemplate);

    private sealed record CompiledMessagePart(string? Text, XPathExpression? Expression, bool IsName);
}

/// <summary>A rule as published, for documentation.</summary>
public sealed record RuleDescription(
    string RuleId,
    string PatternId,
    string Context,
    string Test,
    string Kind,
    Severity Severity,
    string Message);

/// <summary>The outcome of running a rule set, including the raw events needed for SVRL.</summary>
public sealed record SchematronRun(
    string RuleSet,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<SvrlEvent> Events,
    int AssertionsEvaluated,
    bool Truncated);

/// <summary>Events recorded while running a rule set, in the order SVRL expects.</summary>
public abstract record SvrlEvent
{
    private SvrlEvent()
    {
    }

    /// <summary>A pattern was processed.</summary>
    public sealed record ActivePattern(string Id) : SvrlEvent;

    /// <summary>A rule matched a node.</summary>
    public sealed record FiredRule(string Context, string? Id) : SvrlEvent;

    /// <summary>An assertion failed or a report succeeded.</summary>
    public sealed record Fired(AssertionKind Kind, string Id, string? Flag, string Test, string Location, string Text) : SvrlEvent;
}
