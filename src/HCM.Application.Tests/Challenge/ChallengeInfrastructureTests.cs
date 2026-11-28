using System.Net;
using System.Text;
using FluentAssertions;
using FluentValidation;
using HCM.Application.Challenge.Models;
using HCM.Application.Common.Exceptions;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;
using HCM.Infrastructure.Challenge;
using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Task = System.Threading.Tasks.Task;

namespace HCM.Application.Tests.Challenge;

// ── Page tokens (SSRF guard) ────────────────────────────────────────────────────
public class ChallengePageTokenTests
{
    private static readonly Uri Base = new("https://challenge.fhir.example.com/fhir/tenant123/");

    [Fact]
    public void RoundTrip_ReturnsSameUrl()
    {
        var next = new Uri("https://challenge.fhir.example.com/fhir/tenant123/Patient?_count=20&_offset=20");

        ChallengePageToken.Decode(ChallengePageToken.Encode(next), Base).Should().Be(next);
    }

    [Fact]
    public void HttpNextLink_IsUpgradedToHttps()
    {
        // HAPI behind the sandbox proxy emits http:// links (recon Part C)
        var token = ChallengePageToken.Encode(new Uri("http://challenge.fhir.example.com/fhir/tenant123/Patient?_offset=20"));

        var decoded = ChallengePageToken.Decode(token, Base);

        decoded.Scheme.Should().Be("https");
        decoded.Port.Should().Be(443);
    }

    [Theory]
    [InlineData("https://evil.example.com/fhir/tenant123/Patient")]          // other host
    [InlineData("https://challenge.fhir.example.com/fhir/otherTenant/Patient")] // other tenant
    [InlineData("https://user:pw@challenge.fhir.example.com/fhir/tenant123/Patient")] // credentials
    [InlineData("file://challenge.fhir.example.com/fhir/tenant123/Patient")] // other scheme
    public void ForeignUrl_IsRejected(string url)
    {
        var token = ChallengePageToken.Encode(new Uri(url));

        FluentActions.Invoking(() => ChallengePageToken.Decode(token, Base)).Should().Throw<ValidationException>();
    }

    [Theory]
    [InlineData("not base64 !!")]
    [InlineData("aGVsbG8")] // "hello" — not a URL
    public void Garbage_IsRejected(string token) =>
        FluentActions.Invoking(() => ChallengePageToken.Decode(token, Base)).Should().Throw<ValidationException>();
}

// ── Mapper ──────────────────────────────────────────────────────────────────────
public class ChallengeFhirMapperTests
{
    private static Observation Obs(string code, Quantity? value = null) => new()
    {
        Code = new CodeableConcept("http://loinc.org", code),
        Effective = new FhirDateTime("2026-11-28T08:00:00Z"),
        Value = value
    };

    [Fact]
    public void BpPanel_YieldsSystolicAndDiastolicFromComponents()
    {
        var panel = Obs(ChallengeFhirMapper.BpPanel);
        panel.Component.Add(new Observation.ComponentComponent { Code = new CodeableConcept("http://loinc.org", "8480-6"), Value = new Quantity(132, "mm[Hg]") });
        panel.Component.Add(new Observation.ComponentComponent { Code = new CodeableConcept("http://loinc.org", "8462-4"), Value = new Quantity(84, "mm[Hg]") });

        var readings = ChallengeFhirMapper.ToVitalReadings(panel).ToList();

        readings.Should().HaveCount(2);
        readings.Should().Contain(r => r.Kind == VitalKind.SystolicBp && r.Value == 132 && r.Unit == "mmHg");
        readings.Should().Contain(r => r.Kind == VitalKind.DiastolicBp && r.Value == 84);
    }

    [Fact]
    public void FahrenheitTemperature_IsConvertedToCelsius()
    {
        var reading = ChallengeFhirMapper.ToVitalReadings(Obs("8331-1", new Quantity { Value = 101.3m, Code = "[degF]", Unit = "°F" })).Single();

        reading.Kind.Should().Be(VitalKind.Temperature);
        reading.Value.Should().Be(38.5m);
        reading.Unit.Should().Be("°C");
    }

    [Fact]
    public void MatchesAnyCoding_NotJustTheFirst()
    {
        var observation = Obs("unrelated-local-code", new Quantity(97, "%"));
        observation.Code.Coding.Insert(0, new Coding("http://example.org/local", "spo2"));
        observation.Code.Coding.Add(new Coding("http://loinc.org", "59408-5"));

        ChallengeFhirMapper.ToVitalReadings(observation).Single().Kind.Should().Be(VitalKind.SpO2);
    }

    [Fact]
    public void UnrelatedObservation_YieldsNothing() =>
        ChallengeFhirMapper.ToVitalReadings(Obs("39156-5", new Quantity(24, "kg/m2"))).Should().BeEmpty(); // BMI

    [Fact]
    public void ApplyWrite_ChangesOnlyDemographics_PreservingOtherData()
    {
        var patient = new Patient
        {
            Id = "p1",
            Identifier = [new Identifier("urn:mrn", "123")],
            Telecom = [new ContactPoint(ContactPoint.ContactPointSystem.Phone, null, "555-0100")],
            Name = [new HumanName { Use = HumanName.NameUse.Official, Family = "Old", Given = ["Name"], Text = "Name Old" }, new HumanName { Use = HumanName.NameUse.Maiden, Family = "Maiden" }],
        };

        ChallengeFhirMapper.ApplyWrite(patient, new ChallengePatientWrite(["New"], "Family", "female", new DateOnly(1990, 2, 3)));

        patient.Identifier.Should().ContainSingle(i => i.Value == "123");
        patient.Telecom.Should().ContainSingle(t => t.Value == "555-0100");
        patient.Name.Should().HaveCount(2);
        patient.Name[0].Family.Should().Be("Family");
        patient.Name[0].Text.Should().BeNull();
        patient.Name[1].Family.Should().Be("Maiden");
        patient.Gender.Should().Be(AdministrativeGender.Female);
        patient.BirthDate.Should().Be("1990-02-03");
    }

    [Fact]
    public void ToRecord_PartialBirthDate_IsNull() =>
        ChallengeFhirMapper.ToRecord(new Patient { Id = "x", BirthDate = "1985" }).BirthDate.Should().BeNull();
}

// ── Gateway over a stub HTTP server ─────────────────────────────────────────────
public class ChallengeFhirGatewayTests
{
    private const string BaseUrl = "https://fhir.test/fhir/tenant1";
    private static readonly FhirJsonSerializer Json = new();

    // Builds the real DI wiring (token handler + resilience) on top of a stub primary handler
    private static (IChallengeFhirGateway gateway, StubHandler stub) Build(string? token = "secret-token")
    {
        var settings = new Dictionary<string, string?>
        {
            ["ChallengeFhir:BaseUrl"] = BaseUrl,
            ["ChallengeFhir:BearerToken"] = token,
            ["ChallengeFhir:TimeoutSeconds"] = "5",
            ["ChallengeFhir:RetryBaseDelayMilliseconds"] = "1",
        };
        var stub = new StubHandler();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(NullLoggerProvider.Instance));
        services.AddChallengeFhir(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddHttpClient(ChallengeFhirGateway.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => stub);
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<IChallengeFhirGateway>(), stub);
    }

    private static HttpResponseMessage Fhir(Resource resource, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(Json.SerializeToString(resource), Encoding.UTF8, "application/fhir+json") };

    private static Patient Patient(string id, string version) => new()
    {
        Id = id, Meta = new Meta { VersionId = version },
        Name = [new HumanName { Use = HumanName.NameUse.Official, Family = "Khan", Given = ["Zaheer"] }],
        Gender = AdministrativeGender.Male, BirthDate = "1985-04-12"
    };

    private static readonly ChallengePatientWrite Write = new(["Zaheer"], "Khan", "male", new DateOnly(1985, 4, 12));

    [Fact]
    public async Task EveryRequest_CarriesTheBearerToken()
    {
        var (gateway, stub) = Build();
        stub.Respond(_ => Fhir(Patient("p1", "1")));

        await gateway.GetPatientAsync("p1");

        stub.Requests.Single().Authorization.Should().Be("Bearer secret-token");
    }

    [Fact]
    public async Task NoToken_FailsWith503_WithoutCallingTheServer()
    {
        var (gateway, stub) = Build(token: null);

        var act = () => gateway.GetPatientAsync("p1");

        (await act.Should().ThrowAsync<UpstreamFhirException>()).Which.StatusCode.Should().Be(503);
        stub.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Summary_IssuesExactlyOneBatchRequest()
    {
        var (gateway, stub) = Build();
        var observation = new Observation
        {
            Code = new CodeableConcept("http://loinc.org", "8867-4"), Value = new Quantity(72, "/min"),
            Effective = new FhirDateTime("2026-11-28T08:00:00Z")
        };
        var response = new Bundle
        {
            Type = Bundle.BundleType.BatchResponse,
            Entry =
            [
                new() { Resource = Patient("p1", "1"), Response = new Bundle.ResponseComponent { Status = "200 OK" } },
                new() { Resource = new Bundle { Type = Bundle.BundleType.Searchset, Entry = [new() { Resource = observation }] }, Response = new() { Status = "200 OK" } },
                new() { Resource = new Bundle { Type = Bundle.BundleType.Searchset, Entry = [new() { Resource = new Condition { Code = new CodeableConcept { Text = "Asthma" } } }] }, Response = new() { Status = "200 OK" } },
                new() { Resource = new Bundle { Type = Bundle.BundleType.Searchset }, Response = new() { Status = "200 OK" } },
            ]
        };
        stub.Respond(_ => Fhir(response));

        var summary = await gateway.GetClinicalSummaryAsync("p1");

        stub.Requests.Should().ContainSingle();
        stub.Requests[0].Method.Should().Be("POST");
        stub.Requests[0].Body.Should().Contain("\"batch\"").And.Contain("Observation?patient=p1").And.Contain("Condition?patient=p1&clinical-status=active");
        summary.Vitals.Should().ContainSingle(v => v.Kind == VitalKind.HeartRate && v.Value == 72);
        summary.Conditions.Should().ContainSingle(c => c.Display == "Asthma");
    }

    [Fact]
    public async Task Update_ServerReturns412_MapsToConcurrencyConflict()
    {
        var (gateway, stub) = Build();
        stub.Respond(request => request.Method == "GET" ? Fhir(Patient("p1", "1")) : new HttpResponseMessage(HttpStatusCode.PreconditionFailed));

        await FluentActions.Invoking(() => gateway.UpdatePatientAsync("p1", Write, "1"))
            .Should().ThrowAsync<ConcurrencyConflictException>();
        stub.Requests.Last().IfMatch.Should().Be("W/\"1\"");
    }

    [Fact]
    public async Task Update_VersionAlreadyChanged_ConflictsWithoutSendingPut()
    {
        var (gateway, stub) = Build();
        stub.Respond(_ => Fhir(Patient("p1", "2")));

        await FluentActions.Invoking(() => gateway.UpdatePatientAsync("p1", Write, "1"))
            .Should().ThrowAsync<ConcurrencyConflictException>();
        stub.Requests.Should().OnlyContain(request => request.Method == "GET");
    }

    [Fact]
    public async Task Read404_MapsToKeyNotFound()
    {
        var (gateway, stub) = Build();
        stub.Respond(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await FluentActions.Invoking(() => gateway.GetPatientAsync("missing")).Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task TransientGetFailure_IsRetried()
    {
        var (gateway, stub) = Build();
        var calls = 0;
        stub.Respond(_ => ++calls < 3 ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) : Fhir(Patient("p1", "1")));

        var patient = await gateway.GetPatientAsync("p1");

        patient.Id.Should().Be("p1");
        stub.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task TransientPostFailure_IsNotRetried()
    {
        var (gateway, stub) = Build();
        stub.Respond(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        await FluentActions.Invoking(() => gateway.CreatePatientAsync(Write)).Should().ThrowAsync<UpstreamFhirException>();
        stub.Requests.Should().ContainSingle(request => request.Method == "POST");
    }

    [Fact]
    public void RetryPolicy_OnlyAllowsSafeMethods()
    {
        ChallengeFhirServiceCollectionExtensions.IsSafeMethod(HttpMethod.Get).Should().BeTrue();
        ChallengeFhirServiceCollectionExtensions.IsSafeMethod(HttpMethod.Post).Should().BeFalse();
        ChallengeFhirServiceCollectionExtensions.IsSafeMethod(HttpMethod.Put).Should().BeFalse();
    }

    [Fact]
    public async Task Search_NextLinkBecomesOpaqueTokenThatFollowsTheLink()
    {
        var (gateway, stub) = Build();
        var page = new Bundle { Type = Bundle.BundleType.Searchset, Total = 30, Entry = [new() { Resource = Patient("p1", "1") }] };
        page.Link.Add(new Bundle.LinkComponent { Relation = "next", Url = "http://fhir.test/fhir/tenant1/Patient?_count=20&_offset=20" });
        stub.Respond(_ => Fhir(page));

        var first = await gateway.SearchPatientsAsync("kh", 20, null);
        await gateway.SearchPatientsAsync(null, 20, first.NextPageToken);

        stub.Requests[0].Url.Should().Contain("_sort=_id").And.Contain("_total=accurate").And.Contain("name=kh");
        stub.Requests[1].Url.Should().StartWith("https://fhir.test/fhir/tenant1/Patient?").And.Contain("_offset=20");
        first.Total.Should().Be(30);
    }

    // Records requests and replies with a configurable function
    private sealed class StubHandler : HttpMessageHandler
    {
        private Func<RecordedRequest, HttpResponseMessage> _reply = _ => new HttpResponseMessage(HttpStatusCode.InternalServerError);
        public List<RecordedRequest> Requests { get; } = [];

        public void Respond(Func<RecordedRequest, HttpResponseMessage> reply) => _reply = reply;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var recorded = new RecordedRequest(
                request.Method.Method,
                request.RequestUri!.ToString(),
                request.Headers.Authorization?.ToString(),
                request.Headers.IfMatch.FirstOrDefault()?.ToString(),
                request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            Requests.Add(recorded);
            var response = _reply(recorded);
            response.RequestMessage = request;
            return response;
        }
    }

    private sealed record RecordedRequest(string Method, string Url, string? Authorization, string? IfMatch, string? Body);
}

// ── Demo seed design ────────────────────────────────────────────────────────────
public class ChallengeDemoSeedTests
{
    [Fact]
    public void SeedPatients_CoverEveryNews2Band()
    {
        var bands = ChallengeDemoSeed.Patients
            .Select(seed => News2Calculator.Calculate(new LatestVitals(
                seed.Latest.RespiratoryRate, seed.Latest.SpO2, seed.Latest.Systolic, seed.Latest.HeartRate, seed.Latest.Temperature, null))!.Band)
            .Distinct();

        bands.Should().BeEquivalentTo([News2Band.Low, News2Band.LowMedium, News2Band.Medium, News2Band.High]);
    }

    [Fact]
    public void NewPatientTransaction_IsTaggedAndConditional()
    {
        var bundle = ChallengeDemoSeed.BuildNewPatientTransaction(ChallengeDemoSeed.Patients[0], new DateTimeOffset(2026, 11, 28, 10, 30, 0, TimeSpan.Zero));

        bundle.Type.Should().Be(Bundle.BundleType.Transaction);
        bundle.Entry.Should().OnlyContain(entry =>
            entry.Request.Method == Bundle.HTTPVerb.POST
            && entry.Request.IfNoneExist!.StartsWith($"identifier={ChallengeDemoSeed.IdentifierSystem}|")
            && entry.Resource.Meta.Tag.Any(tag => tag.Code == ChallengeDemoSeed.TagCode));
        bundle.Entry.Select(entry => entry.Request.IfNoneExist).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void SeedPatients_HaveUniqueIds() =>
        ChallengeDemoSeed.Patients.Select(seed => seed.SeedId).Should().OnlyHaveUniqueItems();
}
