using System.Reflection;
using System.Text.Json;
using DBNAlliance.Validation.Reports;
using DBNAlliance.Validation.Schematron;

namespace DBNAlliance.Validation.Profiles;

/// <summary>
/// Loads and compiles every DBNAlliance rule set once. By default the rules embedded in this
/// assembly are used; a directory can be given to use newer copies of the same files without
/// rebuilding. Loading fails if any rule set cannot be compiled, so a running validator always
/// has every rule available.
/// </summary>
public sealed class RuleSetCatalog
{
    private readonly Dictionary<string, CompiledRuleSet> _byProfile;

    /// <summary>Loads the rule sets for every built-in profile.</summary>
    /// <param name="rulesDirectory">Optional directory with .sch files that override the embedded copies.</param>
    /// <param name="regexTimeout">Time limit for each regular expression match inside a rule.</param>
    public RuleSetCatalog(string? rulesDirectory = null, TimeSpan? regexTimeout = null)
    {
        var timeout = regexTimeout ?? TimeSpan.FromSeconds(1);
        _byProfile = new Dictionary<string, CompiledRuleSet>(StringComparer.OrdinalIgnoreCase);
        var cache = new Dictionary<string, CompiledRuleSet>(StringComparer.Ordinal);
        var overridden = new List<string>();

        foreach (var profile in DocumentProfiles.All.Where(p => p.RuleSetFile is not null))
        {
            var file = profile.RuleSetFile!;
            if (!cache.TryGetValue(file, out var ruleSet))
            {
                using var stream = OpenRuleFile(file, rulesDirectory, out var fromDirectory);
                if (fromDirectory)
                {
                    overridden.Add(file);
                }

                ruleSet = CompiledRuleSet.Load(stream, Path.GetFileNameWithoutExtension(file), profile.RuleIdPrefix, timeout);
                cache[file] = ruleSet;
            }

            _byProfile[profile.Id] = ruleSet;
        }

        OverriddenFiles = overridden;
        Source = overridden.Count == 0
            ? ReadEmbeddedSource()
            : new RulesSource(Path.GetFullPath(rulesDirectory!), "local override", null);
    }

    /// <summary>Where the rules came from.</summary>
    public RulesSource Source { get; }

    /// <summary>Rule files loaded from the override directory instead of the embedded copies.</summary>
    public IReadOnlyList<string> OverriddenFiles { get; }

    /// <summary>Number of compiled rule sets.</summary>
    public int Count => _byProfile.Values.Distinct().Count();

    /// <summary>The compiled rules for a profile, or <c>null</c> if DBNAlliance publishes none for it.</summary>
    public CompiledRuleSet? For(DocumentProfile profile) =>
        _byProfile.GetValueOrDefault(profile.Id);

    private static Stream OpenRuleFile(string file, string? directory, out bool fromDirectory)
    {
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var path = Path.Combine(directory, file);
            if (File.Exists(path))
            {
                fromDirectory = true;
                return File.OpenRead(path);
            }
        }

        fromDirectory = false;
        return typeof(RuleSetCatalog).Assembly.GetManifestResourceStream($"Rules/{file}")
            ?? throw new SchematronLoadException($"Embedded rule file '{file}' is missing from the assembly.");
    }

    private static RulesSource ReadEmbeddedSource()
    {
        using var stream = typeof(RuleSetCatalog).Assembly.GetManifestResourceStream("Rules/SOURCE.json");
        if (stream is null)
        {
            return new RulesSource("embedded", "unknown", null);
        }

        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        return new RulesSource(
            root.GetProperty("repository").GetString() ?? "embedded",
            root.GetProperty("commit").GetString() ?? "unknown",
            root.TryGetProperty("commitDate", out var date) ? date.GetString() : null);
    }

    /// <summary>XPath 2.0 functions available to rules in addition to XPath 1.0.</summary>
    public static IReadOnlyList<string> SupportedXPathExtensions => XPathFunctionContext.ExtensionFunctions;

    /// <summary>The version of this library, for reports and the API.</summary>
    public static string LibraryVersion { get; } =
        typeof(RuleSetCatalog).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";
}
