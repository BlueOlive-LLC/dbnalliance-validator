namespace DBNAlliance.Validation.Schematron;

/// <summary>A parsed ISO Schematron schema.</summary>
internal sealed record SchematronSchema(
    string? Title,
    string QueryBinding,
    IReadOnlyList<KeyValuePair<string, string>> Namespaces,
    IReadOnlyList<SchematronPattern> Patterns);

/// <summary>A Schematron pattern: a group of rules where each node is handled by the first matching rule.</summary>
internal sealed record SchematronPattern(string? Id, int Index, IReadOnlyList<SchematronRule> Rules);

/// <summary>A Schematron rule: a context pattern and the assertions to evaluate for each matching node.</summary>
internal sealed record SchematronRule(
    string Context,
    string? Id,
    string? Flag,
    string? Role,
    IReadOnlyList<SchematronAssertion> Assertions);

/// <summary>An <c>sch:assert</c> (fires when the test is false) or <c>sch:report</c> (fires when true).</summary>
internal sealed record SchematronAssertion(
    AssertionKind Kind,
    string Test,
    string? Id,
    string? Flag,
    string? Role,
    IReadOnlyList<MessagePart> Message);

/// <summary>Whether an assertion is an <c>sch:assert</c> or an <c>sch:report</c>.</summary>
public enum AssertionKind
{
    /// <summary>Fires when the test is false.</summary>
    Assert,

    /// <summary>Fires when the test is true.</summary>
    Report,
}

/// <summary>Part of an assertion message: literal text, <c>sch:value-of</c> or <c>sch:name</c>.</summary>
internal abstract record MessagePart;

internal sealed record TextPart(string Text) : MessagePart;

internal sealed record ValueOfPart(string Select) : MessagePart;

internal sealed record NamePart(string? Path) : MessagePart;
