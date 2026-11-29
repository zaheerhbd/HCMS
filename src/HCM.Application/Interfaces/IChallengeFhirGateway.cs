using HCM.Application.Challenge.Models;
using HCM.Domain.Challenge;

namespace HCM.Application.Interfaces;

/// <summary>
/// Talks to the external (Medblocks) FHIR R4 challenge server. Implemented in
/// Infrastructure with the Firely SDK; the bearer token never leaves that layer.
///
/// Errors: KeyNotFoundException (404), ConcurrencyConflictException (version
/// mismatch / 412), UpstreamFhirException (server down, timeout, unexpected status).
/// </summary>
public interface IChallengeFhirGateway
{
    /// <summary>
    /// Searches patients sorted by family name. When <paramref name="pageToken"/> is
    /// supplied, name and count are ignored and the encoded next link is followed.
    /// </summary>
    Task<ChallengePatientPage> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default);

    /// <summary>Reads one patient, including its current versionId.</summary>
    Task<ChallengePatientRecord> GetPatientAsync(string id, CancellationToken ct = default);

    /// <summary>Creates a patient; returns it as saved (server-assigned id, version 1).</summary>
    Task<ChallengePatientRecord> CreatePatientAsync(ChallengePatientWrite patient, CancellationToken ct = default);

    /// <summary>
    /// Read-modify-write update of name, gender and birth date only. Sends
    /// If-Match with <paramref name="expectedVersionId"/>; throws
    /// ConcurrencyConflictException if the record changed in the meantime.
    /// </summary>
    Task<ChallengePatientRecord> UpdatePatientAsync(string id, ChallengePatientWrite patient, string expectedVersionId, CancellationToken ct = default);

    /// <summary>Patient + vitals + active conditions + active medications in ONE batch request.</summary>
    Task<ChallengeClinicalBundle> GetClinicalSummaryAsync(string id, CancellationToken ct = default);

    /// <summary>Recent vital-sign readings for many patients in ONE batch request.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<VitalReading>>> GetRecentVitalsAsync(IReadOnlyList<string> patientIds, CancellationToken ct = default);

    /// <summary>
    /// Idempotently seeds demo patients (tagged urn:hcms:challenge|demo-seed) and tops
    /// up their vitals for the current hour. Never modifies untagged resources.
    /// </summary>
    Task<ChallengeSeedResult> SeedDemoDataAsync(DateTimeOffset now, CancellationToken ct = default);
}
