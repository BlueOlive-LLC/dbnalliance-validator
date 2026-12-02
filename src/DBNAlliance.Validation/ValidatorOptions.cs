namespace DBNAlliance.Validation;

/// <summary>Limits and settings for <see cref="DbnaValidator"/>.</summary>
public sealed class ValidatorOptions
{
    /// <summary>Largest document accepted, in bytes. Default 10 MB.</summary>
    public long MaxDocumentBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>Maximum findings reported per document; the rest are counted as truncated. Default 500.</summary>
    public int MaxFindings { get; set; } = 500;

    /// <summary>Validate the documents inside an XHE envelope as well as the envelope. Default <c>true</c>.</summary>
    public bool ValidateEnvelopePayloads { get; set; } = true;

    /// <summary>Maximum number of payloads validated per envelope. Default 10.</summary>
    public int MaxPayloads { get; set; } = 10;
}
