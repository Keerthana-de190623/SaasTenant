namespace SaasTenant.Api.Options;

/// <summary>
/// Configuration for the lightweight request firewall. Ranges may be single
/// IP addresses or CIDR notation, for example "127.0.0.1" or "10.0.0.0/8".
/// </summary>
public sealed class FirewallOptions
{
    public const string SectionName = "Firewall";

    /// <summary>Maximum accepted request body size in bytes (default 1 MiB).</summary>
    public long MaxRequestBodySizeBytes { get; set; } = 1024 * 1024;

    /// <summary>Explicit deny list. Deny always wins over allow.</summary>
    public string[] DeniedIpRanges { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Optional allow list. When non-empty, only these ranges may call the API.
    /// Leave empty in development so localhost works without configuration.
    /// </summary>
    public string[] AllowedIpRanges { get; set; } = Array.Empty<string>();
}
