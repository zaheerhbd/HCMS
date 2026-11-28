using FluentAssertions;
using HCM.Application.Interfaces;
using HCM.Infrastructure.Challenge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace HCM.Application.Tests.Challenge;

/// <summary>
/// Runs only when CHALLENGE_FHIR_LIVE_TOKEN is set (skipped in CI). Example:
///   $env:CHALLENGE_FHIR_LIVE_TOKEN = (dotnet user-secrets list --project src/HCM.API | sls BearerToken) -replace '.* = ',''
///   dotnet test --filter Category=LiveSandbox
/// </summary>
public sealed class LiveSandboxFactAttribute : FactAttribute
{
    public const string TokenVariable = "CHALLENGE_FHIR_LIVE_TOKEN";

    public LiveSandboxFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(TokenVariable)))
            Skip = $"Set {TokenVariable} to run against the live challenge sandbox.";
    }
}

[Trait("Category", "LiveSandbox")]
public class ChallengeLiveSandboxTests
{
    private const string SandboxBaseUrl = "https://challenge.fhir.medblocks.com/fhir/bQcNSs3BROTOK6HbQl81cMN1ox59GSlA";

    private static IChallengeFhirGateway Gateway()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddChallengeFhir(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ChallengeFhir:BaseUrl"] = SandboxBaseUrl,
            ["ChallengeFhir:BearerToken"] = Environment.GetEnvironmentVariable(LiveSandboxFactAttribute.TokenVariable),
        }).Build());
        return services.BuildServiceProvider().GetRequiredService<IChallengeFhirGateway>();
    }

    [LiveSandboxFact]
    public async Task ListsFiveRealPatients_AndPagesWithTheToken()
    {
        var gateway = Gateway();

        var page = await gateway.SearchPatientsAsync(null, 5, null);
        var next = await gateway.SearchPatientsAsync(null, 5, page.NextPageToken);

        page.Items.Should().HaveCount(5);
        page.NextPageToken.Should().NotBeNull();
        next.Items.Should().NotBeEmpty().And.NotIntersectWith(page.Items);
    }

    [LiveSandboxFact]
    public async Task SummaryForARealPatient_ComesBackFromOneBatch()
    {
        var gateway = Gateway();
        var first = (await gateway.SearchPatientsAsync(null, 1, null)).Items.Single();

        var summary = await gateway.GetClinicalSummaryAsync(first.Id);

        summary.Patient.Id.Should().Be(first.Id);
        summary.Vitals.Should().NotBeEmpty();
    }
}
