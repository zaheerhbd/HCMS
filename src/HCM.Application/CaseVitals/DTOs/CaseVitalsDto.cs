using HCM.Application.Challenge.DTOs;

namespace HCM.Application.CaseVitals.DTOs;

// Vitals for one HCMS case: latest value + trend per vital, the NEWS2 score from the
// latest values, and where the readings came from. Uses the same vitals/NEWS2 shapes
// as EHR Connect so the Angular tiles can be shared.
public sealed record CaseVitalsDto(
    ChallengeVitalsDto Vitals,
    News2Dto? News2,
    DateTimeOffset? LastVitalsAt,
    int ReadingCount,
    IReadOnlyList<string> Sources);
