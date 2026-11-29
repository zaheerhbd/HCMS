namespace HCM.Domain.Challenge;

// ── Vital-sign value types used by the FHIR Challenge module ────────────────────
// Pure domain types: no FHIR SDK, no persistence. Infrastructure maps FHIR
// Observations into these; Application and the NEWS2 calculator consume them.

/// <summary>The five vital signs the challenge detail view and NEWS2 use.</summary>
public enum VitalKind
{
    SystolicBp,
    DiastolicBp,
    HeartRate,
    RespiratoryRate,
    Temperature,
    SpO2
}

/// <summary>
/// One measured value of one vital sign.
/// Units are normalised by the mapper: mmHg, /min, °C, %.
/// </summary>
public sealed record VitalReading(VitalKind Kind, decimal Value, string Unit, DateTimeOffset EffectiveAt);

/// <summary>
/// The latest value of each NEWS2 input, or null if never recorded.
/// </summary>
public sealed record LatestVitals(
    decimal? RespiratoryRate,
    decimal? SpO2,
    decimal? SystolicBp,
    decimal? HeartRate,
    decimal? Temperature,
    DateTimeOffset? MostRecentAt)
{
    /// <summary>
    /// Picks the newest reading per kind from an unordered list of readings.
    /// Input: any readings (may be empty). Returns: a LatestVitals snapshot.
    /// </summary>
    public static LatestVitals FromReadings(IEnumerable<VitalReading> readings)
    {
        var newestByKind = readings
            .GroupBy(reading => reading.Kind)
            .ToDictionary(group => group.Key, group => group.MaxBy(reading => reading.EffectiveAt)!);

        decimal? ValueOf(VitalKind kind) => newestByKind.TryGetValue(kind, out var reading) ? reading.Value : null;

        // "Most recent" is the newest timestamp among the NEWS2 inputs only
        DateTimeOffset? mostRecent = newestByKind.Values
            .Where(reading => reading.Kind != VitalKind.DiastolicBp)
            .Select(reading => (DateTimeOffset?)reading.EffectiveAt)
            .DefaultIfEmpty(null)
            .Max();

        return new LatestVitals(
            ValueOf(VitalKind.RespiratoryRate),
            ValueOf(VitalKind.SpO2),
            ValueOf(VitalKind.SystolicBp),
            ValueOf(VitalKind.HeartRate),
            ValueOf(VitalKind.Temperature),
            mostRecent);
    }
}
