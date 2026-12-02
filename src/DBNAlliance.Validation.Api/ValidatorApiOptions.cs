using System.ComponentModel.DataAnnotations;

namespace DBNAlliance.Validation.Api;

/// <summary>Settings from the <c>Validator</c> configuration section.</summary>
public sealed class ValidatorApiOptions
{
    public const string Section = "Validator";

    /// <summary>Largest accepted document in bytes. Default 10 MB.</summary>
    [Range(1024, 100 * 1024 * 1024)]
    public long MaxDocumentBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Maximum findings returned per document.</summary>
    [Range(1, 10_000)]
    public int MaxFindings { get; set; } = 500;

    /// <summary>Optional folder with newer copies of the DBNAlliance .sch files; overrides the embedded rules.</summary>
    public string? RulesDirectory { get; set; }

    /// <summary>Optional folder with XSDs (for example the OASIS UBL 2.3 package). Leave empty to skip XSD validation.</summary>
    public string? SchemaDirectory { get; set; }

    /// <summary>Extra or replacement namespace-to-XSD mappings, relative to <see cref="SchemaDirectory"/>.</summary>
    public Dictionary<string, string> SchemaFiles { get; set; } = [];

    /// <summary>Validation requests allowed per client IP per window.</summary>
    [Range(1, 100_000)]
    public int RateLimitPermits { get; set; } = 60;

    /// <summary>Rate limit window in seconds.</summary>
    [Range(1, 3600)]
    public int RateLimitWindowSeconds { get; set; } = 60;

    /// <summary>Origins allowed to call the API from a browser (for example a page on dbnalliance.org).</summary>
    public string[] AllowedOrigins { get; set; } = [];

    /// <summary>
    /// Set to <c>true</c> only when the API runs behind a trusted reverse proxy, so the client IP
    /// used for rate limiting is taken from X-Forwarded-For.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; }
}
