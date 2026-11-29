namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Settings for the external FHIR challenge server (config section "ChallengeFhir").
/// BaseUrl lives in appsettings.json; BearerToken comes from dotnet user-secrets (dev)
/// or App Service Application Settings `ChallengeFhir__BearerToken` (prod). Never log it.
/// </summary>
public sealed class ChallengeFhirOptions
{
    public const string SectionName = "ChallengeFhir";

    /// <summary>Tenant base URL, e.g. https://challenge.fhir.medblocks.com/fhir/{tenant}.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Bearer token for the challenge server. Optional at startup; calls fail with 503 if missing.</summary>
    public string? BearerToken { get; set; }

    /// <summary>Per-attempt timeout for upstream calls.</summary>
    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>Default patient page size.</summary>
    public int DefaultPageSize { get; set; } = 20;

    /// <summary>Base delay between GET retries (exponential backoff). Tests set this very low.</summary>
    public int RetryBaseDelayMilliseconds { get; set; } = 500;

    /// <summary>True when a token has been configured.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BearerToken);

    /// <summary>The base URL with a guaranteed trailing slash, as a Uri.</summary>
    public Uri BaseUri => new(BaseUrl.TrimEnd('/') + "/");
}
