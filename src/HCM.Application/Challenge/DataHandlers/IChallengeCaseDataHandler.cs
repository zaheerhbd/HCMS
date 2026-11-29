using HCM.Application.Challenge.DTOs;

namespace HCM.Application.Challenge.DataHandlers;

/// <summary>
/// "Open HCMS case": a deliberate ONE-TIME copy of a challenge patient into the
/// HCMS database, plus a new case whose first note is the SBAR handoff.
/// No sync happens afterwards in either direction.
/// </summary>
public interface IChallengeCaseDataHandler
{
    /// <summary>
    /// Copies the patient (or reuses an existing HCMS patient with the same name and
    /// birth date), opens a case assigned to the caller and adds the handoff note.
    /// </summary>
    Task<OpenHcmsCaseResultDto> OpenHcmsCaseAsync(string challengePatientId, Guid userId, CancellationToken ct = default);
}
