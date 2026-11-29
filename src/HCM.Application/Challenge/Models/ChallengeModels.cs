using HCM.Domain.Challenge;

namespace HCM.Application.Challenge.Models;

// ── Gateway-level models ────────────────────────────────────────────────────────
// Plain records exchanged between the Application layer and IChallengeFhirGateway.
// Keeping Firely types out of Application preserves the Clean Architecture rule
// "Application depends only on Domain".

/// <summary>A challenge patient as read from the external FHIR server.</summary>
public sealed record ChallengePatientRecord(
    string Id,
    string VersionId,
    IReadOnlyList<string> GivenNames,
    string Family,
    string? Gender,
    DateOnly? BirthDate);

/// <summary>One page of a patient search.</summary>
/// <param name="NextPageToken">Opaque token for the next page, or null on the last page.</param>
public sealed record ChallengePatientPage(
    IReadOnlyList<ChallengePatientRecord> Items,
    string? NextPageToken,
    int? Total);

/// <summary>The demographic fields HCMS is allowed to write (create or update).</summary>
public sealed record ChallengePatientWrite(
    IReadOnlyList<string> GivenNames,
    string Family,
    string Gender,
    DateOnly BirthDate);

/// <summary>An active condition (problem) on the external server.</summary>
public sealed record ChallengeCondition(string Display, string? Code, string? Onset, string? Severity);

/// <summary>An active medication request on the external server.</summary>
public sealed record ChallengeMedication(string Name, string? DosageText, string? AuthoredOn, string? Requester);

/// <summary>Everything the detail view needs — produced by ONE FHIR batch request.</summary>
public sealed record ChallengeClinicalBundle(
    ChallengePatientRecord Patient,
    IReadOnlyList<VitalReading> Vitals,
    IReadOnlyList<ChallengeCondition> Conditions,
    IReadOnlyList<ChallengeMedication> Medications);

/// <summary>Outcome of seeding demo data.</summary>
public sealed record ChallengeSeedResult(int PatientsProcessed, int ResourcesCreated, int ResourcesAlreadyPresent);
