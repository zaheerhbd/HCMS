using HCM.Application.Challenge.DTOs;

namespace HCM.Application.Challenge.DataHandlers;

/// <summary>
/// Use cases for the FHIR Challenge screens. Data lives on the external FHIR
/// server — nothing here is stored in the HCMS database.
/// </summary>
public interface IChallengePatientDataHandler
{
    /// <summary>Patient list page with a NEWS2 risk per row (≤2 FHIR round trips).</summary>
    Task<ChallengePatientPageDto> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default);

    /// <summary>One patient's demographics including its version.</summary>
    Task<ChallengePatientDto> GetPatientAsync(string id, CancellationToken ct = default);

    /// <summary>Validates and creates a patient on the FHIR server.</summary>
    Task<ChallengePatientDto> CreatePatientAsync(SaveChallengePatientRequest request, CancellationToken ct = default);

    /// <summary>Validates and updates name/gender/birth date with optimistic concurrency.</summary>
    Task<ChallengePatientDto> UpdatePatientAsync(string id, SaveChallengePatientRequest request, string? ifMatchVersion, CancellationToken ct = default);

    /// <summary>Clinical summary for the detail page (ONE FHIR batch, cached 30 s).</summary>
    Task<ChallengeSummaryDto> GetSummaryAsync(string id, CancellationToken ct = default);

    /// <summary>Plain-text SBAR-style shift handoff for one patient.</summary>
    Task<string> GetHandoffTextAsync(string id, CancellationToken ct = default);

    /// <summary>Seeds (or tops up) the tagged demo patients. Admin only.</summary>
    Task<ChallengeSeedResultDto> SeedDemoDataAsync(CancellationToken ct = default);
}
