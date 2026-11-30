using HCM.Application.Challenge.DTOs;
using HCM.Domain.Challenge;

namespace HCM.Application.Challenge;

// Turns raw vital-sign readings into the shapes the UI shows (tiles with trends, NEWS2).
// Shared by EHR Connect (readings from the FHIR server) and the HCMS case Vitals tab
// (readings stored in CaseVitalSigns), so both screens score and display vitals the same way.
public static class VitalsPresenter
{
    // How many points each trend line shows
    public const int SeriesLength = 10;

    // A NEWS2 score based on vitals older than this is flagged as stale
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    // Builds latest value + last-N series per vital kind.
    // Input: readings in any order. Returns: one trend per kind (empty when none recorded).
    public static ChallengeVitalsDto ToVitalsDto(IEnumerable<VitalReading> readings)
    {
        var all = readings as IReadOnlyCollection<VitalReading> ?? readings.ToList();

        VitalTrendDto Trend(VitalKind kind)
        {
            var series = all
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

    // Converts a NEWS2 result into the API shape, flagging it stale when the newest vital is old.
    // Input: calculator result (null = no vitals) and the current time. Returns: DTO or null.
    public static News2Dto? ToNews2Dto(News2Result? result, DateTimeOffset now)
    {
        if (result is null) return null;
        var isStale = result.BasedOn is { } basedOn && now - basedOn > StaleAfter;
        return new News2Dto(
            result.Total,
            result.Band.ToString(),
            result.Parameters.Select(p => new News2ParameterDto(p.Parameter, p.Value, p.Points)).ToList(),
            result.Missing,
            result.IsPartial,
            result.BasedOn,
            isStale);
    }

    // Reverses ToVitalsDto: flattens the trends shown on screen back into readings.
    // Used by "Open HCMS case" to copy exactly the vitals the user was looking at.
    public static IReadOnlyList<VitalReading> ToReadings(ChallengeVitalsDto vitals)
    {
        IEnumerable<VitalReading> From(VitalKind kind, VitalTrendDto trend) =>
            trend.Series.Select(value => new VitalReading(kind, value.Value, value.Unit, value.EffectiveAt));

        return From(VitalKind.SystolicBp, vitals.Systolic)
            .Concat(From(VitalKind.DiastolicBp, vitals.Diastolic))
            .Concat(From(VitalKind.HeartRate, vitals.HeartRate))
            .Concat(From(VitalKind.RespiratoryRate, vitals.RespiratoryRate))
            .Concat(From(VitalKind.Temperature, vitals.Temperature))
            .Concat(From(VitalKind.SpO2, vitals.SpO2))
            .ToList();
    }
}
