using System.Diagnostics;
using System.Net;
using FluentValidation;
using FluentValidation.Results;
using HCM.Application.Challenge.Models;
using HCM.Application.Common.Exceptions;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;
using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Task = System.Threading.Tasks.Task;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Firely-based client for the external FHIR challenge server.
/// - Uses the named HttpClient "ChallengeFhir" (bearer token + GET-only retries).
/// - Detail view and risk board each use ONE FHIR batch request.
/// - Logs operation name, entity ids and duration only — never the token or PHI.
/// </summary>
public sealed class ChallengeFhirGateway : IChallengeFhirGateway
{
    public const string HttpClientName = "ChallengeFhir";

    // ── Query constants ──
    private const string PatientListElements = "id,meta,name,gender,birthDate";
    private const int SummaryVitalsCount = 100;
    private const int RiskVitalsCount = 30;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ChallengeFhirOptions _options;
    private readonly ILogger<ChallengeFhirGateway> _logger;

    public ChallengeFhirGateway(IHttpClientFactory httpClientFactory, IOptions<ChallengeFhirOptions> options, ILogger<ChallengeFhirGateway> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    // ── Patients ────────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public Task<ChallengePatientPage> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default) =>
        RunAsync("search-patients", async client =>
        {
            Bundle? bundle;
            if (!string.IsNullOrEmpty(pageToken))
            {
                // Follow the server's own next link (host-checked, forced to https)
                var nextLink = ChallengePageToken.Decode(pageToken, _options.BaseUri);
                bundle = await client.GetAsync(nextLink, ct) as Bundle;
            }
            else
            {
                // _sort=_id (single-valued) keeps offset paging stable: sorting on the multi-valued
                // 'family' param makes HAPI drop rows for patients with several names (recon Part C).
                // _total=accurate is required: HAPI omits the next link for sorted searches without it.
                var search = new SearchParams()
                    .Add("_count", count.ToString())
                    .Add("_sort", "_id")
                    .Add("_total", "accurate")
                    .Add("_elements", PatientListElements);
                if (!string.IsNullOrWhiteSpace(name)) search.Add("name", name.Trim());
                bundle = await client.SearchAsync<Patient>(search, ct);
            }

            if (bundle is null) throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "The FHIR server returned an empty response.");

            var items = bundle.Entry.Select(entry => entry.Resource).OfType<Patient>().Select(ChallengeFhirMapper.ToRecord).ToList();
            var next = NextLinkOf(bundle);
            return new ChallengePatientPage(items, next is null ? null : ChallengePageToken.Encode(next), bundle.Total);
        }, ct);

    /// <inheritdoc />
    public Task<ChallengePatientRecord> GetPatientAsync(string id, CancellationToken ct = default) =>
        RunAsync("read-patient", async client => ChallengeFhirMapper.ToRecord(await ReadPatientAsync(client, id, ct)), ct, id);

    /// <inheritdoc />
    public Task<ChallengePatientRecord> CreatePatientAsync(ChallengePatientWrite patient, CancellationToken ct = default) =>
        RunAsync("create-patient", async client =>
        {
            var created = await client.CreateAsync(ChallengeFhirMapper.ToNewPatient(patient), ct)
                ?? throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "The FHIR server did not return the created patient.");
            return ChallengeFhirMapper.ToRecord(created);
        }, ct);

    /// <inheritdoc />
    public Task<ChallengePatientRecord> UpdatePatientAsync(string id, ChallengePatientWrite patient, string expectedVersionId, CancellationToken ct = default) =>
        RunAsync("update-patient", async client =>
        {
            // Read-modify-write: PUT replaces the whole resource, so start from the current one
            var current = await ReadPatientAsync(client, id, ct);
            var currentVersion = current.Meta?.VersionId;
            if (currentVersion is not null && currentVersion != expectedVersionId)
                throw new ConcurrencyConflictException("This patient was changed by someone else. Reload to see the latest version.", currentVersion);

            ChallengeFhirMapper.ApplyWrite(current, patient);
            current.Meta ??= new Meta();
            current.Meta.VersionId = expectedVersionId; // sent as If-Match: W/"{version}"

            var updated = await client.UpdateAsync(current, versionAware: true, ct)
                ?? throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "The FHIR server did not return the updated patient.");
            return ChallengeFhirMapper.ToRecord(updated);
        }, ct, id);

    // ── Clinical summary & vitals (batch) ───────────────────────────────────────

    /// <inheritdoc />
    public Task<ChallengeClinicalBundle> GetClinicalSummaryAsync(string id, CancellationToken ct = default) =>
        RunAsync("batch-summary", async client =>
        {
            var safeId = Uri.EscapeDataString(id);
            var batch = NewBatch(
                $"Patient/{safeId}",
                VitalsQuery(safeId, SummaryVitalsCount),
                $"Condition?patient={safeId}&clinical-status=active",
                $"MedicationRequest?patient={safeId}&status=active");

            var response = await client.TransactionAsync(batch, ct) ?? throw EmptyResponse();
            var entries = response.Entry;
            if (entries.Count != 4) throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "Unexpected batch response from the FHIR server.");

            // Entry order matches request order
            if (StatusOf(entries[0]) == HttpStatusCode.NotFound || entries[0].Resource is not Patient patient)
                throw new KeyNotFoundException($"Patient {id} was not found on the FHIR server.");

            var vitals = ResourcesOf<Observation>(entries[1]).SelectMany(ChallengeFhirMapper.ToVitalReadings).ToList();
            var conditions = ResourcesOf<Condition>(entries[2]).Select(ChallengeFhirMapper.ToCondition).ToList();
            var medications = ResourcesOf<MedicationRequest>(entries[3]).Select(ChallengeFhirMapper.ToMedication).ToList();
            return new ChallengeClinicalBundle(ChallengeFhirMapper.ToRecord(patient), vitals, conditions, medications);
        }, ct, id);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<VitalReading>>> GetRecentVitalsAsync(IReadOnlyList<string> patientIds, CancellationToken ct = default)
    {
        if (patientIds.Count == 0) return new Dictionary<string, IReadOnlyList<VitalReading>>();

        return await RunAsync("batch-recent-vitals", async client =>
        {
            var batch = NewBatch(patientIds.Select(patientId => VitalsQuery(Uri.EscapeDataString(patientId), RiskVitalsCount)).ToArray());
            var response = await client.TransactionAsync(batch, ct) ?? throw EmptyResponse();

            // One response entry per requested patient, in order
            var result = new Dictionary<string, IReadOnlyList<VitalReading>>();
            for (var index = 0; index < patientIds.Count; index++)
            {
                var entry = index < response.Entry.Count ? response.Entry[index] : null;
                result[patientIds[index]] = entry is null
                    ? []
                    : ResourcesOf<Observation>(entry).SelectMany(ChallengeFhirMapper.ToVitalReadings).ToList();
            }
            return (IReadOnlyDictionary<string, IReadOnlyList<VitalReading>>)result;
        }, ct);
    }

    // ── Demo seeding ────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public Task<ChallengeSeedResult> SeedDemoDataAsync(DateTimeOffset now, CancellationToken ct = default) =>
        RunAsync("seed-demo", async client =>
        {
            // Which seed patients already exist? (one search by tag)
            var existing = await FindSeededPatientsAsync(client, ct);
            int created = 0, alreadyPresent = 0;

            // New patients: one transaction each (patient + history + problems + meds)
            foreach (var seed in ChallengeDemoSeed.Patients.Where(seed => !existing.ContainsKey(seed.SeedId)))
            {
                var (c, a) = CountOutcomes(await client.TransactionAsync(ChallengeDemoSeed.BuildNewPatientTransaction(seed, now), ct));
                created += c; alreadyPresent += a;
            }

            // Existing patients: one transaction topping up a reading set for the current hour
            var topUps = ChallengeDemoSeed.Patients.Where(seed => existing.ContainsKey(seed.SeedId)).ToList();
            if (topUps.Count > 0)
            {
                var (c, a) = CountOutcomes(await client.TransactionAsync(ChallengeDemoSeed.BuildTopUpTransaction(topUps, existing, now), ct));
                created += c; alreadyPresent += a;
            }

            return new ChallengeSeedResult(ChallengeDemoSeed.Patients.Count, created, alreadyPresent);
        }, ct);

    // Maps seed id → server patient id for already-seeded patients
    private static async Task<Dictionary<string, string>> FindSeededPatientsAsync(FhirClient client, CancellationToken ct)
    {
        var search = new SearchParams()
            .Add("_tag", $"{ChallengeDemoSeed.TagSystem}|{ChallengeDemoSeed.TagCode}")
            .Add("_count", "100")
            .Add("_elements", "id,identifier");
        var bundle = await client.SearchAsync<Patient>(search, ct);
        var map = new Dictionary<string, string>();
        foreach (var patient in bundle?.Entry.Select(entry => entry.Resource).OfType<Patient>() ?? [])
        {
            var seedId = patient.Identifier.FirstOrDefault(identifier => identifier.System == ChallengeDemoSeed.IdentifierSystem)?.Value;
            if (seedId is not null && patient.Id is not null) map[seedId] = patient.Id;
        }
        return map;
    }

    // Counts "201 Created" vs "200 OK" (conditional create matched an existing resource)
    private static (int created, int alreadyPresent) CountOutcomes(Bundle? response)
    {
        var statuses = response?.Entry.Select(StatusOf).ToList() ?? [];
        return (statuses.Count(status => status == HttpStatusCode.Created), statuses.Count(status => status == HttpStatusCode.OK));
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    // Vital-sign Observation search for one patient, newest first, filtered by LOINC code
    private static string VitalsQuery(string escapedPatientId, int count)
    {
        var codes = string.Join(",", ChallengeFhirMapper.VitalSearchCodes.Select(code => $"{ChallengeFhirMapper.Loinc}|{code}"));
        return $"Observation?patient={escapedPatientId}&code={Uri.EscapeDataString(codes)}&_sort=-date&_count={count}";
    }

    // Builds a batch Bundle of relative GET requests
    private static Bundle NewBatch(params string[] relativeUrls) => new()
    {
        Type = Bundle.BundleType.Batch,
        Entry = relativeUrls.Select(url => new Bundle.EntryComponent
        {
            Request = new Bundle.RequestComponent { Method = Bundle.HTTPVerb.GET, Url = url }
        }).ToList()
    };

    // Resources of type T inside a batch-response entry (a searchset Bundle)
    private static IEnumerable<T> ResourcesOf<T>(Bundle.EntryComponent entry) where T : Resource =>
        entry.Resource is Bundle searchset ? searchset.Entry.Select(inner => inner.Resource).OfType<T>() : [];

    // Parses "200 OK" → HttpStatusCode.OK
    private static HttpStatusCode? StatusOf(Bundle.EntryComponent entry)
    {
        var text = entry.Response?.Status;
        if (text is null || text.Length < 3 || !int.TryParse(text[..3], out var code)) return null;
        return (HttpStatusCode)code;
    }

    // The bundle's next link as an absolute Uri, or null
    private Uri? NextLinkOf(Bundle bundle)
    {
        var link = bundle.Link.FirstOrDefault(l => l.Relation == "next")?.Url;
        if (string.IsNullOrEmpty(link)) return null;
        return Uri.TryCreate(link, UriKind.Absolute, out var absolute) ? absolute : new Uri(_options.BaseUri, link);
    }

    // Reads a Patient or throws KeyNotFoundException
    private static async Task<Patient> ReadPatientAsync(FhirClient client, string id, CancellationToken ct) =>
        await client.ReadAsync<Patient>($"Patient/{Uri.EscapeDataString(id)}", ct: ct)
            ?? throw new KeyNotFoundException($"Patient {id} was not found on the FHIR server.");

    private static UpstreamFhirException EmptyResponse() =>
        new(UpstreamFhirException.BadGateway, "The FHIR server returned an empty response.");

    // Creates a Firely client on the resilient, token-bearing named HttpClient
    private FhirClient CreateClient()
    {
        var httpClient = _httpClientFactory.CreateClient(HttpClientName);
        var settings = new FhirClientSettings
        {
            PreferredFormat = ResourceFormat.Json,
            ReturnPreference = ReturnPreference.Representation,
            VerifyFhirVersion = false,
            // Outer safety net; per-attempt and total timeouts come from the resilience pipeline
            Timeout = (int)TimeSpan.FromSeconds(_options.TimeoutSeconds * 4).TotalMilliseconds,
        };
        return new FhirClient(_options.BaseUri, httpClient, settings);
    }

    /// <summary>
    /// Runs one gateway operation: checks configuration, times it, logs safely and
    /// translates transport/FHIR errors into Application exceptions.
    /// </summary>
    private async Task<T> RunAsync<T>(string operation, Func<FhirClient, Task<T>> action, CancellationToken ct, string? entityId = null)
    {
        if (!_options.IsConfigured)
            throw new UpstreamFhirException(UpstreamFhirException.ServiceUnavailable, "The FHIR challenge server is not configured.");

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await action(CreateClient());
            _logger.LogInformation("ChallengeFhir {Operation} {EntityId} succeeded in {ElapsedMs} ms", operation, entityId, stopwatch.ElapsedMilliseconds);
            return result;
        }
        catch (FhirOperationException exception)
        {
            _logger.LogWarning("ChallengeFhir {Operation} {EntityId} failed with HTTP {Status} in {ElapsedMs} ms", operation, entityId, (int)exception.Status, stopwatch.ElapsedMilliseconds);
            throw Translate(exception, entityId);
        }
        catch (Exception exception) when (exception is TimeoutRejectedException || (exception is TaskCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogWarning("ChallengeFhir {Operation} {EntityId} timed out after {ElapsedMs} ms", operation, entityId, stopwatch.ElapsedMilliseconds);
            throw new UpstreamFhirException(UpstreamFhirException.GatewayTimeout, "The FHIR server took too long to respond. Please try again.", exception);
        }
        catch (BrokenCircuitException exception)
        {
            _logger.LogWarning("ChallengeFhir {Operation} short-circuited (server recently failing)", operation);
            throw new UpstreamFhirException(UpstreamFhirException.ServiceUnavailable, "The FHIR server is temporarily unavailable. Please try again shortly.", exception);
        }
        catch (HttpRequestException exception)
        {
            _logger.LogWarning("ChallengeFhir {Operation} {EntityId} transport error {Error}", operation, entityId, exception.HttpRequestError);
            throw new UpstreamFhirException(UpstreamFhirException.BadGateway, "Couldn't reach the FHIR server.", exception);
        }
    }

    // Maps a FHIR HTTP error status to the matching Application exception
    private static Exception Translate(FhirOperationException exception, string? entityId) => exception.Status switch
    {
        HttpStatusCode.NotFound or HttpStatusCode.Gone =>
            new KeyNotFoundException($"Patient {entityId} was not found on the FHIR server."),
        HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict =>
            new ConcurrencyConflictException("This patient was changed by someone else. Reload to see the latest version."),
        HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
            new ValidationException("The FHIR server rejected the data.",
                [new ValidationFailure(string.Empty, FirstDiagnostic(exception) ?? "The FHIR server rejected the data.")]),
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new UpstreamFhirException(UpstreamFhirException.BadGateway, "The FHIR server rejected HCMS's credentials."),
        _ => new UpstreamFhirException(UpstreamFhirException.BadGateway, "The FHIR server returned an unexpected error.")
    };

    // First OperationOutcome diagnostic (server validation message), if any
    private static string? FirstDiagnostic(FhirOperationException exception) =>
        exception.Outcome?.Issue.Select(issue => issue.Diagnostics).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
}
