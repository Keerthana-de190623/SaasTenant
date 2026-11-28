namespace SaasTenant.Api.Dtos;

public sealed record SecurityProbeResult(
    string Name,
    int Status,
    int Expected,
    bool Passed,
    string Detail);

public sealed record SecuritySimulationResult(
    IReadOnlyList<SecurityProbeResult> Probes,
    int RateLimitResponses,
    DateTimeOffset ExecutedAtUtc);
