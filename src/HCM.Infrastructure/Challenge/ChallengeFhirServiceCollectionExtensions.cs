using HCM.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;

namespace HCM.Infrastructure.Challenge;

/// <summary>DI wiring for the FHIR challenge client.</summary>
public static class ChallengeFhirServiceCollectionExtensions
{
    // ── Resilience tuning ──
    private const int MaxGetRetries = 2;
    private const int TotalTimeoutMultiplier = 3;

    /// <summary>
    /// Registers options (validated at startup), the bearer-token handler, the named
    /// "ChallengeFhir" HttpClient with GET-only retries + timeouts + circuit breaker,
    /// and the gateway.
    /// </summary>
    public static IServiceCollection AddChallengeFhir(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ChallengeFhirOptions>()
            .Bind(configuration.GetSection(ChallengeFhirOptions.SectionName))
            .Validate(options => Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
                "ChallengeFhir:BaseUrl must be an absolute https URL.")
            .Validate(options => options.TimeoutSeconds is > 0 and <= 120, "ChallengeFhir:TimeoutSeconds must be 1–120.")
            .ValidateOnStart();

        services.AddTransient<ChallengeBearerTokenHandler>();

        services.AddHttpClient(ChallengeFhirGateway.HttpClientName)
            .AddHttpMessageHandler<ChallengeBearerTokenHandler>()
            .AddResilienceHandler("challenge-fhir", (pipeline, context) =>
            {
                var options = context.ServiceProvider.GetRequiredService<IOptions<ChallengeFhirOptions>>().Value;
                var attemptTimeout = TimeSpan.FromSeconds(options.TimeoutSeconds);

                // Outermost: total budget for all attempts
                pipeline.AddTimeout(attemptTimeout * TotalTimeoutMultiplier);

                // Retries: transient 5xx/408/429 on GET/HEAD only. POST/PUT are never
                // retried, so a slow "create patient" can't create a duplicate.
                var retry = new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = MaxGetRetries,
                    Delay = TimeSpan.FromMilliseconds(options.RetryBaseDelayMilliseconds),
                    BackoffType = Polly.DelayBackoffType.Exponential,
                    UseJitter = true,
                    ShouldHandle = args => ValueTask.FromResult(
                        IsSafeMethod(args.Context.GetRequestMessage()?.Method)
                        && HttpClientResiliencePredicates.IsTransient(args.Outcome)),
                };
                pipeline.AddRetry(retry);

                // Stop hammering a server that is clearly down
                pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    SamplingDuration = attemptTimeout * 2 + TimeSpan.FromSeconds(1),
                    MinimumThroughput = 10,
                    FailureRatio = 0.8,
                    BreakDuration = TimeSpan.FromSeconds(15),
                });

                // Innermost: per-attempt timeout
                pipeline.AddTimeout(attemptTimeout);
            });

        services.AddScoped<IChallengeFhirGateway, ChallengeFhirGateway>();
        services.AddHostedService<ChallengeFhirWarmupService>();
        return services;
    }

    /// <summary>Only idempotent, side-effect-free methods may be retried.</summary>
    public static bool IsSafeMethod(HttpMethod? method) => method == HttpMethod.Get || method == HttpMethod.Head;
}
