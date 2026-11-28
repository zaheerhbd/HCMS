using System.Net.Http.Headers;
using Microsoft.Extensions.Options;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Adds "Authorization: Bearer {token}" to every request on the "ChallengeFhir"
/// HttpClient. The token is read from options on each call and is never logged.
/// </summary>
public sealed class ChallengeBearerTokenHandler(IOptionsMonitor<ChallengeFhirOptions> options) : DelegatingHandler
{
    /// <summary>Attaches the bearer token (when configured) and forwards the request.</summary>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = options.CurrentValue.BearerToken;
        if (!string.IsNullOrWhiteSpace(token))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return base.SendAsync(request, cancellationToken);
    }
}
