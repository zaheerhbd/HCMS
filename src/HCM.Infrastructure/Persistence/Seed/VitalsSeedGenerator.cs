using HCM.Domain.Challenge;

namespace HCM.Infrastructure.Persistence.Seed;

// Generates believable, synthetic vital-sign histories for demo cases.
// Deterministic: the same case number always gets the same profile and values,
// so re-running the seed on a fresh database reproduces the same demo.
public static class VitalsSeedGenerator
{
    // Which NEWS2 picture a case's vitals paint
    public enum Profile
    {
        Stable,         // all normal → NEWS2 Low
        Watch,          // one red parameter (SpO₂ 91%) → NEWS2 Low-medium
        Unwell,         // tachycardic, fast breathing, febrile → NEWS2 Medium
        Deteriorating   // drifts from normal to septic-looking → NEWS2 High
    }

    // Cycle used to spread profiles across cases: mostly stable, some of each risk level
    private static readonly Profile[] ProfileCycle =
        [Profile.Stable, Profile.Stable, Profile.Watch, Profile.Unwell, Profile.Stable, Profile.Deteriorating];

    // Readings are taken at these times before the anchor (newest last)
    private static readonly int[] HoursBeforeAnchor = [30, 24, 18, 12, 6, 2];

    // One set of values for all six vitals
    private sealed record VitalSet(decimal Systolic, decimal Diastolic, decimal HeartRate, decimal RespiratoryRate, decimal Temperature, decimal SpO2);

    // Normal adult values; also the starting point for the deteriorating profile
    private static readonly VitalSet Normal = new(122, 78, 74, 16, 36.8m, 97);

    // Final (newest) values per profile — chosen to land clearly inside the intended NEWS2 band
    private static readonly Dictionary<Profile, VitalSet> Targets = new()
    {
        [Profile.Stable] = Normal,
        [Profile.Watch] = Normal with { SpO2 = 91 },                                                  // SpO₂ ≤91 scores 3
        [Profile.Unwell] = Normal with { HeartRate = 112, RespiratoryRate = 22, Temperature = 38.4m }, // 2+2+1 = 5
        [Profile.Deteriorating] = new(98, 60, 118, 26, 38.8m, 92)                                     // 2+2+3+2+1 = 10
    };

    // Picks a profile for the n-th case (0-based, ordered by case number)
    public static Profile ProfileFor(int caseIndex) => ProfileCycle[caseIndex % ProfileCycle.Length];

    // Builds six readings of each vital ending two hours before the anchor time.
    // Inputs: case number (seeds the small random jitter), profile, anchor (now, or when the case closed).
    // Returns: 36 readings. The newest set equals the profile's target exactly, so its NEWS2 band is guaranteed.
    public static IReadOnlyList<VitalReading> Generate(string caseNumber, Profile profile, DateTimeOffset anchor)
    {
        var random = new Random(StableSeed(caseNumber));
        var target = Targets[profile];
        var readings = new List<VitalReading>();

        for (var step = 0; step < HoursBeforeAnchor.Length; step++)
        {
            var isNewest = step == HoursBeforeAnchor.Length - 1;
            var at = anchor.AddHours(-HoursBeforeAnchor[step]);

            // Deteriorating cases slide from normal to the target; others hover around the target
            var progress = profile == Profile.Deteriorating ? (decimal)step / (HoursBeforeAnchor.Length - 1) : 1m;
            var values = Blend(Normal, target, progress);

            // Small natural variation on older readings only (keeps the newest set exact)
            decimal Jitter(decimal value, decimal spread) =>
                isNewest ? value : value + (decimal)Math.Round((random.NextDouble() * 2 - 1) * (double)spread, 1);

            readings.Add(new VitalReading(VitalKind.SystolicBp, Math.Round(Jitter(values.Systolic, 4)), "mmHg", at));
            readings.Add(new VitalReading(VitalKind.DiastolicBp, Math.Round(Jitter(values.Diastolic, 3)), "mmHg", at));
            readings.Add(new VitalReading(VitalKind.HeartRate, Math.Round(Jitter(values.HeartRate, 3)), "/min", at));
            readings.Add(new VitalReading(VitalKind.RespiratoryRate, Math.Round(Jitter(values.RespiratoryRate, 1)), "/min", at));
            readings.Add(new VitalReading(VitalKind.Temperature, Math.Round(Jitter(values.Temperature, 0.2m), 1), "°C", at));
            readings.Add(new VitalReading(VitalKind.SpO2, Math.Min(100, Math.Round(Jitter(values.SpO2, 0.6m))), "%", at));
        }

        return readings;
    }

    // ===== Helpers =====

    // Linear mix of two value sets (0 = from, 1 = to)
    private static VitalSet Blend(VitalSet from, VitalSet to, decimal t) => new(
        from.Systolic + (to.Systolic - from.Systolic) * t,
        from.Diastolic + (to.Diastolic - from.Diastolic) * t,
        from.HeartRate + (to.HeartRate - from.HeartRate) * t,
        from.RespiratoryRate + (to.RespiratoryRate - from.RespiratoryRate) * t,
        from.Temperature + (to.Temperature - from.Temperature) * t,
        from.SpO2 + (to.SpO2 - from.SpO2) * t);

    // string.GetHashCode() changes between runs; this doesn't
    private static int StableSeed(string text)
    {
        unchecked
        {
            var hash = 17;
            foreach (var character in text)
                hash = hash * 31 + character;
            return hash;
        }
    }
}
