using System.Globalization;
using System.Text.RegularExpressions;
using FluentValidation;
using FluentValidation.Results;
using HCM.Application.Challenge.DTOs;
using HCM.Application.Challenge.Models;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;
using Microsoft.Extensions.Caching.Memory;

namespace HCM.Application.Challenge.DataHandlers;

/// <summary>
/// Business logic + validation for the FHIR Challenge module (see docs/FHIR_CHALLENGE_PLAN.md).
/// - Validates writes here, mirroring the Angular form rules.
/// - Computes NEWS2 from the latest vitals.
/// - Caches the summary (30 s) and per-patient vitals (60 s); writes invalidate both.
/// </summary>
public sealed partial class ChallengePatientDataHandler : IChallengePatientDataHandler
{
    // ── Validation limits ──
    public const int MaxNameLength = 100;
    public const int MinPageSize = 1;
    public const int MaxPageSize = 50;
    public static readonly DateOnly EarliestBirthDate = new(1900, 1, 1);
    public static readonly IReadOnlySet<string> AllowedGenders = new HashSet<string> { "male", "female", "other", "unknown" };

    // ── Display / caching ──
    private const int SeriesLength = 10;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);
    private static readonly TimeSpan SummaryCacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan VitalsCacheDuration = TimeSpan.FromSeconds(60);

    private readonly IChallengeFhirGateway _gateway;
    private readonly IMemoryCache _cache;
    private readonly TimeProvider _clock;

    public ChallengePatientDataHandler(IChallengeFhirGateway gateway, IMemoryCache cache, TimeProvider clock)
    {
        _gateway = gateway;
        _cache = cache;
        _clock = clock;
    }

    // ── List / risk board ───────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task<ChallengePatientPageDto> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default)
    {
        var failures = new List<ValidationFailure>();
        if (count is < MinPageSize or > MaxPageSize)
            failures.Add(new ValidationFailure("count", $"Page size must be between {MinPageSize} and {MaxPageSize}."));
        if (name?.Length > MaxNameLength)
            failures.Add(new ValidationFailure("name", $"Search text cannot exceed {MaxNameLength} characters."));
        ThrowIfAny(failures);

        // Round trip 1: the page of patients
        var page = await _gateway.SearchPatientsAsync(name, count, pageToken, ct);

        // Round trip 2 (at most): latest vitals for the patients not already cached
        var vitalsById = await GetVitalsForAsync(page.Items.Select(patient => patient.Id).ToList(), ct);

        // Upstream pages are ordered by id (stable paging); present each page A–Z by name
        var items = page.Items
            .OrderBy(patient => patient.Family, StringComparer.OrdinalIgnoreCase)
            .ThenBy(patient => string.Join(' ', patient.GivenNames), StringComparer.OrdinalIgnoreCase)
            .Select(patient =>
        {
            var readings = vitalsById.GetValueOrDefault(patient.Id) ?? [];
            var latest = LatestVitals.FromReadings(readings);
            return new ChallengePatientListItemDto(ToDto(patient), ToNews2Dto(News2Calculator.Calculate(latest)), latest.MostRecentAt);
        }).ToList();

        return new ChallengePatientPageDto(items, page.NextPageToken, page.Total);
    }

    // Returns vitals per patient id, fetching only cache misses in a single batch
    private async Task<Dictionary<string, IReadOnlyList<VitalReading>>> GetVitalsForAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        var result = new Dictionary<string, IReadOnlyList<VitalReading>>();
        var misses = new List<string>();
        foreach (var id in ids)
        {
            if (_cache.TryGetValue(VitalsKey(id), out IReadOnlyList<VitalReading>? cached) && cached is not null) result[id] = cached;
            else misses.Add(id);
        }

        if (misses.Count == 0) return result;

        var fetched = await _gateway.GetRecentVitalsAsync(misses, ct);
        foreach (var id in misses)
        {
            var readings = fetched.GetValueOrDefault(id) ?? [];
            _cache.Set(VitalsKey(id), readings, VitalsCacheDuration);
            result[id] = readings;
        }
        return result;
    }

    // ── Single patient CRUD ─────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task<ChallengePatientDto> GetPatientAsync(string id, CancellationToken ct = default)
    {
        ValidateId(id);
        return ToDto(await _gateway.GetPatientAsync(id, ct));
    }

    /// <inheritdoc />
    public async Task<ChallengePatientDto> CreatePatientAsync(SaveChallengePatientRequest request, CancellationToken ct = default)
    {
        var write = ValidateWrite(request);
        return ToDto(await _gateway.CreatePatientAsync(write, ct));
    }

    /// <inheritdoc />
    public async Task<ChallengePatientDto> UpdatePatientAsync(string id, SaveChallengePatientRequest request, string? ifMatchVersion, CancellationToken ct = default)
    {
        ValidateId(id);
        var version = NormaliseVersion(ifMatchVersion) ?? NormaliseVersion(request.Version);
        var failures = new List<ValidationFailure>();
        if (version is null)
            failures.Add(new ValidationFailure("version", "The record version is required (send If-Match or version)."));

        var write = ValidateWrite(request, failures);
        var updated = await _gateway.UpdatePatientAsync(id, write, version!, ct);

        // Writes invalidate cached views of this patient
        _cache.Remove(SummaryKey(id));
        _cache.Remove(VitalsKey(id));
        return ToDto(updated);
    }

    // ── Detail / summary ────────────────────────────────────────────────────────

    /// <inheritdoc />
    public async Task<ChallengeSummaryDto> GetSummaryAsync(string id, CancellationToken ct = default)
    {
        ValidateId(id);
        if (_cache.TryGetValue(SummaryKey(id), out ChallengeSummaryDto? cached) && cached is not null)
            return cached;

        var bundle = await _gateway.GetClinicalSummaryAsync(id, ct);
        var latest = LatestVitals.FromReadings(bundle.Vitals);
        var summary = new ChallengeSummaryDto(
            Demographics: ToDto(bundle.Patient),
            Vitals: ToVitalsDto(bundle.Vitals),
            Conditions: bundle.Conditions.Select(c => new ChallengeConditionDto(c.Display, c.Code, c.Onset, c.Severity)).ToList(),
            Medications: bundle.Medications.Select(m => new ChallengeMedicationDto(m.Name, m.DosageText, m.AuthoredOn, m.Requester)).ToList(),
            News2: ToNews2Dto(News2Calculator.Calculate(latest)),
            LastVitalsAt: latest.MostRecentAt);

        _cache.Set(SummaryKey(id), summary, SummaryCacheDuration);
        return summary;
    }

    /// <inheritdoc />
    public async Task<string> GetHandoffTextAsync(string id, CancellationToken ct = default) =>
        ChallengeHandoffFormatter.Format(await GetSummaryAsync(id, ct), _clock.GetUtcNow());

    /// <inheritdoc />
    public async Task<ChallengeSeedResultDto> SeedDemoDataAsync(CancellationToken ct = default)
    {
        var result = await _gateway.SeedDemoDataAsync(_clock.GetUtcNow(), ct);
        return new ChallengeSeedResultDto(result.PatientsProcessed, result.ResourcesCreated, result.ResourcesAlreadyPresent);
    }

    // ── Validation ──────────────────────────────────────────────────────────────

    // FHIR logical id: 1–64 chars of [A-Za-z0-9-.]
    [GeneratedRegex("^[A-Za-z0-9\\-\\.]{1,64}$")]
    private static partial Regex FhirIdPattern();

    private static void ValidateId(string id)
    {
        if (string.IsNullOrEmpty(id) || !FhirIdPattern().IsMatch(id))
            throw new ValidationException("Invalid patient id.", [new ValidationFailure("id", "Invalid patient id.")]);
    }

    /// <summary>
    /// Applies the write rules (same as the Angular form):
    /// at least one given name; family required; each name ≤ 100 chars;
    /// gender ∈ {male, female, other, unknown}; birth date YYYY-MM-DD, not in the
    /// future and not before 1900-01-01. Throws ValidationException with per-field errors.
    /// </summary>
    private ChallengePatientWrite ValidateWrite(SaveChallengePatientRequest request, List<ValidationFailure>? failures = null)
    {
        failures ??= [];

        var givenNames = (request.GivenNames ?? [])
            .Select(given => given?.Trim() ?? string.Empty)
            .Where(given => given.Length > 0)
            .ToList();
        if (givenNames.Count == 0)
            failures.Add(new ValidationFailure("givenNames", "At least one given name is required."));
        else if (givenNames.Any(given => given.Length > MaxNameLength))
            failures.Add(new ValidationFailure("givenNames", $"Each given name cannot exceed {MaxNameLength} characters."));

        var family = request.Family?.Trim() ?? string.Empty;
        if (family.Length == 0)
            failures.Add(new ValidationFailure("family", "Family name is required."));
        else if (family.Length > MaxNameLength)
            failures.Add(new ValidationFailure("family", $"Family name cannot exceed {MaxNameLength} characters."));

        var gender = request.Gender?.Trim() ?? string.Empty;
        if (!AllowedGenders.Contains(gender))
            failures.Add(new ValidationFailure("gender", "Gender must be one of: male, female, other, unknown."));

        var birthDate = ValidateBirthDate(request.BirthDate, failures);

        ThrowIfAny(failures);
        return new ChallengePatientWrite(givenNames, family, gender, birthDate!.Value);
    }

    // Parses and range-checks the birth date; adds a failure and returns null if invalid
    private DateOnly? ValidateBirthDate(string? text, List<ValidationFailure> failures)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            failures.Add(new ValidationFailure("birthDate", "Date of birth is required."));
            return null;
        }
        if (!DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            failures.Add(new ValidationFailure("birthDate", "Date of birth must be a valid date (YYYY-MM-DD)."));
            return null;
        }

        var today = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);
        if (date > today) failures.Add(new ValidationFailure("birthDate", "Date of birth cannot be in the future."));
        else if (date < EarliestBirthDate) failures.Add(new ValidationFailure("birthDate", "Date of birth cannot be before 1900-01-01."));
        return date;
    }

    private static void ThrowIfAny(List<ValidationFailure> failures)
    {
        if (failures.Count > 0) throw new ValidationException("Validation failed.", failures);
    }

    // Accepts 3, "3", W/"3" or "W/\"3\"" and returns 3
    private static string? NormaliseVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var value = raw.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) value = value[2..];
        value = value.Trim('"');
        return value.Length == 0 ? null : value;
    }

    // ── Mapping ─────────────────────────────────────────────────────────────────

    private ChallengePatientDto ToDto(ChallengePatientRecord patient)
    {
        var displayName = string.Join(' ', patient.GivenNames.Append(patient.Family).Where(part => !string.IsNullOrWhiteSpace(part)));
        return new ChallengePatientDto(
            patient.Id,
            patient.VersionId,
            patient.GivenNames,
            patient.Family,
            patient.Gender,
            patient.BirthDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            displayName.Length > 0 ? displayName : "(no name)",
            patient.BirthDate is { } birthDate ? AgeOn(birthDate, DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime)) : null);
    }

    /// <summary>Whole years between birth date and the given day.</summary>
    public static int AgeOn(DateOnly birthDate, DateOnly today)
    {
        var age = today.Year - birthDate.Year;
        if (today < birthDate.AddYears(age)) age--;
        return age;
    }

    private News2Dto? ToNews2Dto(News2Result? result)
    {
        if (result is null) return null;
        var isStale = result.BasedOn is { } basedOn && _clock.GetUtcNow() - basedOn > StaleAfter;
        return new News2Dto(
            result.Total,
            result.Band.ToString(),
            result.Parameters.Select(p => new News2ParameterDto(p.Parameter, p.Value, p.Points)).ToList(),
            result.Missing,
            result.IsPartial,
            result.BasedOn,
            isStale);
    }

    // Builds latest + last-10 series per vital kind
    private static ChallengeVitalsDto ToVitalsDto(IReadOnlyList<VitalReading> readings)
    {
        VitalTrendDto Trend(VitalKind kind)
        {
            var series = readings
                .Where(reading => reading.Kind == kind)
                .OrderBy(reading => reading.EffectiveAt)
                .TakeLast(SeriesLength)
                .Select(reading => new VitalValueDto(reading.Value, reading.Unit, reading.EffectiveAt))
                .ToList();
            return new VitalTrendDto(series.LastOrDefault(), series);
        }

        return new ChallengeVitalsDto(
            Trend(VitalKind.SystolicBp), Trend(VitalKind.DiastolicBp), Trend(VitalKind.HeartRate),
            Trend(VitalKind.RespiratoryRate), Trend(VitalKind.Temperature), Trend(VitalKind.SpO2));
    }

    private static string SummaryKey(string id) => $"challenge:summary:{id}";
    private static string VitalsKey(string id) => $"challenge:vitals:{id}";
}
