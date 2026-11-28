namespace HCM.Domain.Challenge;

// ── NEWS2 (National Early Warning Score 2) ──────────────────────────────────────
// Royal College of Physicians, 2017. Decision support only — not a diagnosis.
// Scores five physiological parameters; consciousness (ACVPU) and supplemental
// oxygen are not captured in the challenge data, so they are assumed "Alert" and
// "room air" (0 points) and the result is always flagged accordingly.

/// <summary>NEWS2 clinical risk band.</summary>
public enum News2Band
{
    Low,        // aggregate 0–4, no single parameter scoring 3
    LowMedium,  // aggregate 0–4 but at least one parameter scored 3
    Medium,     // aggregate 5–6
    High        // aggregate 7 or more
}

/// <summary>Score for one NEWS2 parameter.</summary>
public sealed record News2ParameterScore(string Parameter, decimal Value, int Points);

/// <summary>Result of a NEWS2 calculation.</summary>
public sealed record News2Result(
    int Total,
    News2Band Band,
    IReadOnlyList<News2ParameterScore> Parameters,
    IReadOnlyList<string> Missing,
    DateTimeOffset? BasedOn)
{
    /// <summary>True when one or more of the five scored parameters had no value.</summary>
    public bool IsPartial => Missing.Count > 0;
}

/// <summary>Pure NEWS2 calculator (SpO₂ Scale 1).</summary>
public static class News2Calculator
{
    // ── Parameter names (also used in API output) ──
    public const string RespiratoryRate = "RespiratoryRate";
    public const string SpO2 = "SpO2";
    public const string SystolicBp = "SystolicBp";
    public const string HeartRate = "HeartRate";
    public const string Temperature = "Temperature";

    // ── Band thresholds ──
    private const int HighThreshold = 7;
    private const int MediumThreshold = 5;
    private const int RedScore = 3;

    /// <summary>
    /// Calculates NEWS2 from the latest vitals.
    /// Input: latest value per parameter (nulls allowed).
    /// Returns: the score, or null when not a single parameter is present.
    /// </summary>
    public static News2Result? Calculate(LatestVitals vitals)
    {
        var scored = new List<News2ParameterScore>();
        var missing = new List<string>();

        // Scores one parameter if present, otherwise records it as missing
        void Score(string name, decimal? value, Func<decimal, int> scorer)
        {
            if (value is null) missing.Add(name);
            else scored.Add(new News2ParameterScore(name, value.Value, scorer(value.Value)));
        }

        Score(RespiratoryRate, vitals.RespiratoryRate, ScoreRespiratoryRate);
        Score(SpO2, vitals.SpO2, ScoreSpO2Scale1);
        Score(SystolicBp, vitals.SystolicBp, ScoreSystolicBp);
        Score(HeartRate, vitals.HeartRate, ScoreHeartRate);
        Score(Temperature, vitals.Temperature, ScoreTemperature);

        if (scored.Count == 0)
            return null;

        var total = scored.Sum(parameter => parameter.Points);
        var anyRedScore = scored.Any(parameter => parameter.Points == RedScore);
        return new News2Result(total, ToBand(total, anyRedScore), scored, missing, vitals.MostRecentAt);
    }

    /// <summary>Maps an aggregate score to its band (a single 3 lifts Low to LowMedium).</summary>
    public static News2Band ToBand(int total, bool anyParameterScoredThree) => total switch
    {
        >= HighThreshold => News2Band.High,
        >= MediumThreshold => News2Band.Medium,
        _ when anyParameterScoredThree => News2Band.LowMedium,
        _ => News2Band.Low
    };

    // ── Parameter scoring tables (RCP NEWS2 chart) ──

    /// <summary>Respiration rate per minute: ≤8→3, 9–11→1, 12–20→0, 21–24→2, ≥25→3.</summary>
    public static int ScoreRespiratoryRate(decimal breathsPerMinute) => breathsPerMinute switch
    {
        <= 8 => 3,
        <= 11 => 1,
        <= 20 => 0,
        <= 24 => 2,
        _ => 3
    };

    /// <summary>SpO₂ Scale 1 (%): ≤91→3, 92–93→2, 94–95→1, ≥96→0.</summary>
    public static int ScoreSpO2Scale1(decimal percent) => percent switch
    {
        <= 91 => 3,
        <= 93 => 2,
        <= 95 => 1,
        _ => 0
    };

    /// <summary>Systolic BP (mmHg): ≤90→3, 91–100→2, 101–110→1, 111–219→0, ≥220→3.</summary>
    public static int ScoreSystolicBp(decimal mmHg) => mmHg switch
    {
        <= 90 => 3,
        <= 100 => 2,
        <= 110 => 1,
        <= 219 => 0,
        _ => 3
    };

    /// <summary>Pulse per minute: ≤40→3, 41–50→1, 51–90→0, 91–110→1, 111–130→2, ≥131→3.</summary>
    public static int ScoreHeartRate(decimal beatsPerMinute) => beatsPerMinute switch
    {
        <= 40 => 3,
        <= 50 => 1,
        <= 90 => 0,
        <= 110 => 1,
        <= 130 => 2,
        _ => 3
    };

    /// <summary>Temperature (°C): ≤35.0→3, 35.1–36.0→1, 36.1–38.0→0, 38.1–39.0→1, ≥39.1→2.</summary>
    public static int ScoreTemperature(decimal celsius) => celsius switch
    {
        <= 35.0m => 3,
        <= 36.0m => 1,
        <= 38.0m => 0,
        <= 39.0m => 1,
        _ => 2
    };
}
