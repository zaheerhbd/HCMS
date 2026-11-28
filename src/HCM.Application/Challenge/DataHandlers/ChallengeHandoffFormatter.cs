using System.Globalization;
using System.Text;
using HCM.Application.Challenge.DTOs;

namespace HCM.Application.Challenge.DataHandlers;

/// <summary>
/// Formats a clinical summary as a plain-text SBAR handoff (Situation, Background,
/// Assessment, Recommendation) for shift change, and as the first note on a case
/// opened from the challenge screen.
/// </summary>
public static class ChallengeHandoffFormatter
{
    /// <summary>Maximum note length accepted by CaseNoteDataHandler.</summary>
    public const int MaxLength = 5000;

    /// <summary>
    /// Builds the SBAR text. Input: summary + current time. Returns: ≤ 5000 chars.
    /// </summary>
    public static string Format(ChallengeSummaryDto summary, DateTimeOffset now)
    {
        var text = new StringBuilder();
        var patient = summary.Demographics;
        var news2 = summary.News2;

        text.AppendLine($"HANDOFF — {patient.DisplayName} ({Describe(patient)}) · FHIR id {patient.Id}");
        text.AppendLine($"Generated {now:yyyy-MM-dd HH:mm} UTC from the FHIR challenge server.");
        text.AppendLine();

        // S — Situation
        text.AppendLine("S — Situation");
        text.AppendLine(news2 is null
            ? "  NEWS2 not available: no vital signs recorded."
            : $"  NEWS2 {news2.Total} ({BandLabel(news2.Band)}){(news2.IsPartial ? ", partial: missing " + string.Join(", ", news2.Missing) : string.Empty)}{(news2.IsStale ? ", vitals older than 24 h" : string.Empty)}.");
        text.AppendLine();

        // B — Background
        text.AppendLine("B — Background");
        text.AppendLine(summary.Conditions.Count == 0
            ? "  No active conditions."
            : "  Active problems: " + string.Join("; ", summary.Conditions.Select(condition => condition.Display)) + ".");
        text.AppendLine(summary.Medications.Count == 0
            ? "  No active medications."
            : "  Active medications: " + string.Join("; ", summary.Medications.Select(m => m.DosageText is null ? m.Name : $"{m.Name} ({m.DosageText})")) + ".");
        text.AppendLine();

        // A — Assessment
        text.AppendLine("A — Assessment (latest vitals)");
        var vitals = summary.Vitals;
        text.AppendLine($"  BP {Value(vitals.Systolic.Latest)}/{Value(vitals.Diastolic.Latest)} mmHg · HR {Value(vitals.HeartRate.Latest)} /min · RR {Value(vitals.RespiratoryRate.Latest)} /min");
        text.AppendLine($"  Temp {Value(vitals.Temperature.Latest)} °C · SpO₂ {Value(vitals.SpO2.Latest)} %");
        text.AppendLine(summary.LastVitalsAt is { } at ? $"  Recorded {at.ToUniversalTime():yyyy-MM-dd HH:mm} UTC." : "  No vitals on record.");
        text.AppendLine();

        // R — Recommendation (generic RCP NEWS2 escalation guidance)
        text.AppendLine("R — Recommendation");
        text.AppendLine("  " + Recommendation(news2));
        text.AppendLine();
        text.Append("Decision support only (RCP NEWS2); consciousness and supplemental O₂ were not recorded and are assumed Alert / room air.");

        var result = text.ToString();
        return result.Length <= MaxLength ? result : result[..MaxLength];
    }

    // "female, 76 y, DOB 1948-03-02"
    private static string Describe(ChallengePatientDto patient)
    {
        var parts = new List<string>();
        if (patient.Gender is not null) parts.Add(patient.Gender);
        if (patient.Age is not null) parts.Add($"{patient.Age} y");
        if (patient.BirthDate is not null) parts.Add($"DOB {patient.BirthDate}");
        return parts.Count == 0 ? "no demographics" : string.Join(", ", parts);
    }

    private static string Value(VitalValueDto? value) =>
        value is null ? "—" : value.Value.ToString("0.#", CultureInfo.InvariantCulture);

    public static string BandLabel(string band) => band switch
    {
        "LowMedium" => "low-medium",
        _ => band.ToLowerInvariant()
    };

    // RCP NEWS2 clinical-response thresholds, paraphrased
    private static string Recommendation(News2Dto? news2) => news2?.Band switch
    {
        null => "Record a full set of observations.",
        "High" => "Urgent: emergency assessment by a clinical team with critical-care competencies; continuous monitoring.",
        "Medium" => "Urgent review by a clinician; consider escalation; monitor at least hourly.",
        "LowMedium" => "Urgent ward-based response: review by a registered nurse/clinician for the parameter scoring 3; at least hourly observations.",
        _ => "Continue routine monitoring (at least 4–12 hourly per local policy)."
    };
}
