using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using HCM.API.Tests.Fixtures;
using HCM.Application.Challenge.DTOs;
using HCM.Application.Challenge.Models;
using HCM.Application.Common.Exceptions;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HCM.API.Tests.Challenge;

// Boots the real pipeline (JWT, RBAC, middleware, controller, DataHandler) with the
// external FHIR server replaced by an in-memory fake.
public class ChallengeApiFactory : ApiFactory
{
    public InMemoryChallengeGateway Gateway { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IChallengeFhirGateway>();
            services.AddSingleton<IChallengeFhirGateway>(Gateway);
        });
    }
}

public class ChallengeControllerTests : IClassFixture<ChallengeApiFactory>
{
    private readonly ChallengeApiFactory _factory;

    public ChallengeControllerTests(ChallengeApiFactory factory) => _factory = factory;

    private HttpClient ClientAs(string role)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestAuth.MintToken(_factory, role));
        return client;
    }

    private static object ValidBody(string family = "Khan") => new
    {
        givenNames = new[] { "Zaheer" }, family, gender = "male", birthDate = "1985-04-12"
    };

    [Fact]
    public async Task List_Unauthenticated_Returns401() =>
        (await _factory.CreateClient().GetAsync("/api/challenge/patients")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task List_AsReadOnly_Returns200WithRisk()
    {
        _factory.Gateway.Add("risk-1", "Okafor", vitals: true);

        var page = await ClientAs("ReadOnly").GetFromJsonAsync<ChallengePatientPageDto>("/api/challenge/patients?count=20");

        page!.Items.Should().Contain(item => item.Patient.Id == "risk-1" && item.Risk!.Band == "High");
    }

    [Fact]
    public async Task Create_AsClinician_Returns201WithLocationAndETag()
    {
        var response = await ClientAs("Clinician").PostAsJsonAsync("/api/challenge/patients", ValidBody());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location!.ToString().Should().Contain("/api/challenge/patients/");
        response.Headers.ETag!.Tag.Should().Be("\"1\"");
    }

    [Fact]
    public async Task Create_AsReadOnly_Returns403() =>
        (await ClientAs("ReadOnly").PostAsJsonAsync("/api/challenge/patients", ValidBody())).StatusCode.Should().Be(HttpStatusCode.Forbidden);

    [Fact]
    public async Task Create_InvalidBody_Returns400WithPerFieldErrors()
    {
        var response = await ClientAs("CareCoordinator").PostAsJsonAsync("/api/challenge/patients",
            new { givenNames = new[] { "A" }, family = "", gender = "M", birthDate = "2999-01-01" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        errors.GetProperty("family").EnumerateArray().Should().NotBeEmpty();
        errors.GetProperty("gender").EnumerateArray().Should().NotBeEmpty();
        errors.GetProperty("birthDate")[0].GetString().Should().Contain("future");
    }

    [Fact]
    public async Task Update_WithStaleIfMatch_Returns409()
    {
        _factory.Gateway.Add("conflict-1", "Khan", version: "3");
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/challenge/patients/conflict-1") { Content = JsonContent.Create(ValidBody()) };
        request.Headers.TryAddWithoutValidation("If-Match", "W/\"2\"");

        var response = await ClientAs("Clinician").SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Update_WithCurrentIfMatch_Returns200AndNewETag()
    {
        _factory.Gateway.Add("update-1", "Khan", version: "1");
        var request = new HttpRequestMessage(HttpMethod.Put, "/api/challenge/patients/update-1") { Content = JsonContent.Create(ValidBody("Khanum")) };
        request.Headers.TryAddWithoutValidation("If-Match", "W/\"1\"");

        var response = await ClientAs("Clinician").SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.ETag!.Tag.Should().Be("\"2\"");
    }

    [Fact]
    public async Task Summary_UnknownPatient_Returns404() =>
        (await ClientAs("Clinician").GetAsync("/api/challenge/patients/nobody/summary")).StatusCode.Should().Be(HttpStatusCode.NotFound);

    [Fact]
    public async Task UpstreamDown_Returns502ProblemDetails()
    {
        var response = await ClientAs("Clinician").GetAsync($"/api/challenge/patients/{InMemoryChallengeGateway.UpstreamDownId}");

        response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Handoff_ReturnsPlainText()
    {
        _factory.Gateway.Add("handoff-1", "Okafor", vitals: true);

        var response = await ClientAs("ReadOnly").GetAsync("/api/challenge/patients/handoff-1/handoff");

        response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        (await response.Content.ReadAsStringAsync()).Should().Contain("S — Situation");
    }

    [Theory]
    [InlineData("CareCoordinator")]
    [InlineData("Clinician")]
    public async Task Seed_AsNonAdmin_Returns403(string role) =>
        (await ClientAs(role).PostAsync("/api/challenge/seed", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

    [Fact]
    public async Task OpenCase_CopiesVitalsIntoTheNewCase()
    {
        _factory.Gateway.Add("vitals-copy", "Okafor", vitals: true);
        var admin = await TestAuth.LoginAsClientAsync(_factory, "admin", "Admin@123!");

        var open = await admin.PostAsync("/api/challenge/patients/vitals-copy/open-case", null);
        open.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await open.Content.ReadFromJsonAsync<OpenHcmsCaseResultDto>();
        result!.VitalsCopied.Should().Be(5);

        using var vitals = JsonDocument.Parse(await admin.GetStringAsync($"/api/cases/{result.CaseNumber}/vitals"));
        vitals.RootElement.GetProperty("readingCount").GetInt32().Should().Be(5);
        vitals.RootElement.GetProperty("news2").GetProperty("band").GetString().Should().Be("High");
        vitals.RootElement.GetProperty("sources")[0].GetString().Should().Be("EHR Connect");
    }

    [Fact]
    public async Task CaseVitals_SeededCase_ReturnsDemoVitals()
    {
        var admin = await TestAuth.LoginAsClientAsync(_factory, "admin", "Admin@123!");
        using var cases = JsonDocument.Parse(await admin.GetStringAsync("/api/cases?page=1&pageSize=1"));
        var caseNumber = cases.RootElement.GetProperty("items")[0].GetProperty("caseNumber").GetString();

        using var vitals = JsonDocument.Parse(await ClientAs("ReadOnly").GetStringAsync($"/api/cases/{caseNumber}/vitals"));

        vitals.RootElement.GetProperty("readingCount").GetInt32().Should().BeGreaterThanOrEqualTo(36);
        vitals.RootElement.GetProperty("news2").ValueKind.Should().Be(JsonValueKind.Object);
    }

    [Fact]
    public async Task CaseVitals_UnknownCase_Returns404() =>
        (await ClientAs("Clinician").GetAsync("/api/cases/CASE-1999-00000/vitals")).StatusCode.Should().Be(HttpStatusCode.NotFound);

    [Fact]
    public async Task OpenCase_AsClinician_Returns403() =>
        (await ClientAs("Clinician").PostAsync("/api/challenge/patients/x/open-case", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
}

// In-memory FHIR server stand-in for API tests
public sealed class InMemoryChallengeGateway : IChallengeFhirGateway
{
    public const string UpstreamDownId = "upstream-down";
    private readonly Dictionary<string, ChallengePatientRecord> _patients = new();
    private readonly Dictionary<string, List<VitalReading>> _vitals = new();

    public void Add(string id, string family, string version = "1", bool vitals = false)
    {
        lock (_patients) _patients[id] = new ChallengePatientRecord(id, version, ["Test"], family, "female", new DateOnly(1948, 3, 2));
        if (vitals)
        {
            var at = DateTimeOffset.UtcNow.AddHours(-1);
            lock (_vitals) _vitals[id] =
            [
                new(VitalKind.RespiratoryRate, 26, "/min", at), new(VitalKind.SpO2, 91, "%", at),
                new(VitalKind.SystolicBp, 96, "mmHg", at), new(VitalKind.HeartRate, 118, "/min", at),
                new(VitalKind.Temperature, 38.6m, "°C", at),
            ];
        }
    }

    private ChallengePatientRecord Find(string id)
    {
        if (id == UpstreamDownId) throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "Couldn't reach the FHIR server.");
        lock (_patients) return _patients.TryGetValue(id, out var patient) ? patient : throw new KeyNotFoundException($"Patient {id} was not found.");
    }

    public Task<ChallengePatientPage> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default)
    {
        lock (_patients) return Task.FromResult(new ChallengePatientPage(_patients.Values.Take(count).ToList(), null, _patients.Count));
    }

    public Task<ChallengePatientRecord> GetPatientAsync(string id, CancellationToken ct = default) => Task.FromResult(Find(id));

    public Task<ChallengePatientRecord> CreatePatientAsync(ChallengePatientWrite patient, CancellationToken ct = default)
    {
        var record = new ChallengePatientRecord(Guid.NewGuid().ToString("N"), "1", patient.GivenNames, patient.Family, patient.Gender, patient.BirthDate);
        lock (_patients) _patients[record.Id] = record;
        return Task.FromResult(record);
    }

    public Task<ChallengePatientRecord> UpdatePatientAsync(string id, ChallengePatientWrite patient, string expectedVersionId, CancellationToken ct = default)
    {
        var current = Find(id);
        if (current.VersionId != expectedVersionId) throw new ConcurrencyConflictException("changed");
        var updated = new ChallengePatientRecord(id, (int.Parse(current.VersionId) + 1).ToString(), patient.GivenNames, patient.Family, patient.Gender, patient.BirthDate);
        lock (_patients) _patients[id] = updated;
        return Task.FromResult(updated);
    }

    public Task<ChallengeClinicalBundle> GetClinicalSummaryAsync(string id, CancellationToken ct = default)
    {
        var patient = Find(id);
        lock (_vitals) return Task.FromResult(new ChallengeClinicalBundle(patient, _vitals.GetValueOrDefault(id) ?? [], [], []));
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<VitalReading>>> GetRecentVitalsAsync(IReadOnlyList<string> patientIds, CancellationToken ct = default)
    {
        lock (_vitals)
        {
            IReadOnlyDictionary<string, IReadOnlyList<VitalReading>> result =
                patientIds.ToDictionary(id => id, id => (IReadOnlyList<VitalReading>)(_vitals.GetValueOrDefault(id) ?? []));
            return Task.FromResult(result);
        }
    }

    public Task<ChallengeSeedResult> SeedDemoDataAsync(DateTimeOffset now, CancellationToken ct = default) =>
        Task.FromResult(new ChallengeSeedResult(16, 0, 0));
}
