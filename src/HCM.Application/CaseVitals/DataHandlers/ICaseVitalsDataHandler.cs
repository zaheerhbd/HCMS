using HCM.Application.CaseVitals.DTOs;
using HCM.Domain.Challenge;

namespace HCM.Application.CaseVitals.DataHandlers;

public interface ICaseVitalsDataHandler
{
    // Latest vitals, trends and NEWS2 for a case. Throws KeyNotFoundException for an unknown case.
    Task<CaseVitalsDto> GetVitalsAsync(string caseNumber, CancellationToken ct = default);

    // Stores readings against a case, skipping any already stored (same kind + time).
    // Returns how many new readings were saved.
    Task<int> ImportReadingsAsync(string caseNumber, IReadOnlyList<VitalReading> readings, string source, Guid? userId, CancellationToken ct = default);
}
