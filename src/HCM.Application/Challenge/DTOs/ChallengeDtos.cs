namespace HCM.Application.Challenge.DTOs;

// ── API DTOs for /api/challenge ─────────────────────────────────────────────────
// Shapes returned to (and accepted from) the Angular client. Mirrored as TypeScript
// interfaces in src-ng/hcm-web/src/app/core/models/challenge.models.ts.

/// <summary>A challenge patient's demographics.</summary>
public sealed record ChallengePatientDto(
    string Id,
    string Version,
    IReadOnlyList<string> GivenNames,
    string Family,
    string? Gender,
    string? BirthDate,      // YYYY-MM-DD
    string DisplayName,
    int? Age);

/// <summary>One NEWS2 parameter score.</summary>
public sealed record News2ParameterDto(string Parameter, decimal Value, int Points);

/// <summary>NEWS2 result for display (band: Low | LowMedium | Medium | High).</summary>
public sealed record News2Dto(
    int Total,
    string Band,
    IReadOnlyList<News2ParameterDto> Parameters,
    IReadOnlyList<string> Missing,
    bool IsPartial,
    DateTimeOffset? BasedOn,
    bool IsStale);

/// <summary>A row on the patient list / risk board.</summary>
public sealed record ChallengePatientListItemDto(
    ChallengePatientDto Patient,
    News2Dto? Risk,
    DateTimeOffset? LastVitalsAt);

/// <summary>One page of the patient list.</summary>
public sealed record ChallengePatientPageDto(
    IReadOnlyList<ChallengePatientListItemDto> Items,
    string? NextPageToken,
    int? Total);

/// <summary>Create/update request body. Version is required for updates (or send If-Match).</summary>
public sealed class SaveChallengePatientRequest
{
    public List<string>? GivenNames { get; set; }
    public string? Family { get; set; }
    public string? Gender { get; set; }
    public string? BirthDate { get; set; }   // YYYY-MM-DD
    public string? Version { get; set; }
}

/// <summary>A single vital value.</summary>
public sealed record VitalValueDto(decimal Value, string Unit, DateTimeOffset EffectiveAt);

/// <summary>Latest value plus a short history (oldest → newest) for one vital sign.</summary>
public sealed record VitalTrendDto(VitalValueDto? Latest, IReadOnlyList<VitalValueDto> Series);

/// <summary>The five vitals shown on the detail page (BP carries systolic + diastolic).</summary>
public sealed record ChallengeVitalsDto(
    VitalTrendDto Systolic,
    VitalTrendDto Diastolic,
    VitalTrendDto HeartRate,
    VitalTrendDto RespiratoryRate,
    VitalTrendDto Temperature,
    VitalTrendDto SpO2);

public sealed record ChallengeConditionDto(string Display, string? Code, string? Onset, string? Severity);

public sealed record ChallengeMedicationDto(string Name, string? DosageText, string? AuthoredOn, string? Requester);

/// <summary>Everything on the detail page — built from ONE FHIR batch.</summary>
public sealed record ChallengeSummaryDto(
    ChallengePatientDto Demographics,
    ChallengeVitalsDto Vitals,
    IReadOnlyList<ChallengeConditionDto> Conditions,
    IReadOnlyList<ChallengeMedicationDto> Medications,
    News2Dto? News2,
    DateTimeOffset? LastVitalsAt);

/// <summary>Result of the "Open HCMS case" one-time copy (VitalsCopied = readings stored on the new case).</summary>
public sealed record OpenHcmsCaseResultDto(string Mrn, string CaseNumber, bool PatientAlreadyExisted, int VitalsCopied = 0);

/// <summary>Result of seeding demo data.</summary>
public sealed record ChallengeSeedResultDto(int PatientsProcessed, int ResourcesCreated, int ResourcesAlreadyPresent);
