using System.Globalization;
using HCM.Application.Challenge.Models;
using HCM.Domain.Challenge;
using Hl7.Fhir.Model;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Pure mapping between Firely FHIR resources and the Application-layer challenge
/// records. No I/O — every method is unit-tested.
/// </summary>
public static class ChallengeFhirMapper
{
    // ── Code systems ──
    public const string Loinc = "http://loinc.org";

    // ── LOINC codes for the vital signs we read (see docs/challenge-recon.md) ──
    public const string BpPanel = "85354-9";
    public const string BpPanelAlt = "55284-4";
    public const string Systolic = "8480-6";
    public const string Diastolic = "8462-4";
    public const string HeartRate = "8867-4";
    public const string RespiratoryRate = "9279-1";
    public const string BodyTemperature = "8310-5";
    public const string OralTemperature = "8331-1";
    public const string SpO2 = "59408-5";
    public const string SpO2Arterial = "2708-6";

    /// <summary>Every code used to filter vital-sign Observation searches.</summary>
    public static readonly string[] VitalSearchCodes =
        [BpPanel, BpPanelAlt, Systolic, HeartRate, RespiratoryRate, BodyTemperature, OralTemperature, SpO2, SpO2Arterial];

    // Single-value Observations (code → kind); BP comes from panel components
    private static readonly Dictionary<string, VitalKind> SimpleVitals = new()
    {
        [Systolic] = VitalKind.SystolicBp,
        [Diastolic] = VitalKind.DiastolicBp,
        [HeartRate] = VitalKind.HeartRate,
        [RespiratoryRate] = VitalKind.RespiratoryRate,
        [BodyTemperature] = VitalKind.Temperature,
        [OralTemperature] = VitalKind.Temperature,
        [SpO2] = VitalKind.SpO2,
        [SpO2Arterial] = VitalKind.SpO2,
    };

    // ── Patient ─────────────────────────────────────────────────────────────────

    /// <summary>Maps a FHIR Patient to a ChallengePatientRecord (official name preferred).</summary>
    public static ChallengePatientRecord ToRecord(Patient patient)
    {
        var name = PrimaryName(patient);
        return new ChallengePatientRecord(
            Id: patient.Id ?? string.Empty,
            VersionId: patient.Meta?.VersionId ?? "1",
            GivenNames: name?.Given?.Where(given => !string.IsNullOrWhiteSpace(given)).ToList() ?? [],
            Family: name?.Family ?? string.Empty,
            Gender: GenderToCode(patient.Gender),
            BirthDate: ParseFullDate(patient.BirthDate));
    }

    /// <summary>Builds a new FHIR Patient from validated write fields.</summary>
    public static Patient ToNewPatient(ChallengePatientWrite write)
    {
        var patient = new Patient();
        ApplyWrite(patient, write);
        return patient;
    }

    /// <summary>
    /// Changes ONLY name, gender and birth date on an existing resource, preserving
    /// identifiers, telecom, address and extensions (PUT is a full replace).
    /// </summary>
    public static void ApplyWrite(Patient patient, ChallengePatientWrite write)
    {
        var name = PrimaryName(patient);
        if (name is null)
        {
            name = new HumanName { Use = HumanName.NameUse.Official };
            patient.Name.Insert(0, name);
        }

        name.Family = write.Family;
        name.Given = write.GivenNames.ToList();
        name.Text = null; // a stale display text would contradict the new parts
        patient.Gender = CodeToGender(write.Gender);
        patient.BirthDate = write.BirthDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // Picks the official name, falling back to the first name
    private static HumanName? PrimaryName(Patient patient) =>
        patient.Name.FirstOrDefault(name => name.Use == HumanName.NameUse.Official) ?? patient.Name.FirstOrDefault();

    /// <summary>FHIR AdministrativeGender → lowercase code ("male", "female", "other", "unknown").</summary>
    public static string? GenderToCode(AdministrativeGender? gender) => gender switch
    {
        AdministrativeGender.Male => "male",
        AdministrativeGender.Female => "female",
        AdministrativeGender.Other => "other",
        AdministrativeGender.Unknown => "unknown",
        _ => null
    };

    /// <summary>Lowercase gender code → FHIR AdministrativeGender (input is pre-validated).</summary>
    public static AdministrativeGender CodeToGender(string code) => code switch
    {
        "male" => AdministrativeGender.Male,
        "female" => AdministrativeGender.Female,
        "other" => AdministrativeGender.Other,
        _ => AdministrativeGender.Unknown
    };

    // Parses "YYYY-MM-DD"; partial dates ("1985", "1985-04") return null
    private static DateOnly? ParseFullDate(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    // ── Vital signs ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Extracts zero or more vital readings from one Observation. Matches on ANY
    /// LOINC coding; BP panels yield systolic + diastolic from component[];
    /// Fahrenheit temperatures are converted to Celsius.
    /// </summary>
    public static IEnumerable<VitalReading> ToVitalReadings(Observation observation)
    {
        var effectiveAt = EffectiveTime(observation);
        if (effectiveAt is null) yield break;

        var codes = LoincCodes(observation.Code).ToHashSet();

        // Blood-pressure panel: values live in components
        if (codes.Contains(BpPanel) || codes.Contains(BpPanelAlt))
        {
            foreach (var component in observation.Component)
            {
                foreach (var componentCode in LoincCodes(component.Code))
                {
                    if (componentCode is not (Systolic or Diastolic)) continue;
                    if (component.Value is Quantity { Value: not null } quantity)
                        yield return Normalise(SimpleVitals[componentCode], quantity, effectiveAt.Value);
                    break;
                }
            }
            yield break;
        }

        // Single-value vital: first matching coding wins
        foreach (var code in codes)
        {
            if (!SimpleVitals.TryGetValue(code, out var kind)) continue;
            if (observation.Value is Quantity { Value: not null } quantity)
                yield return Normalise(kind, quantity, effectiveAt.Value);
            yield break;
        }
    }

    // Converts units into the canonical unit per kind
    private static VitalReading Normalise(VitalKind kind, Quantity quantity, DateTimeOffset effectiveAt)
    {
        var value = quantity.Value!.Value;
        return kind switch
        {
            VitalKind.Temperature when IsFahrenheit(quantity) =>
                new VitalReading(kind, Math.Round((value - 32m) * 5m / 9m, 1), "°C", effectiveAt),
            VitalKind.Temperature => new VitalReading(kind, Math.Round(value, 1), "°C", effectiveAt),
            VitalKind.SystolicBp or VitalKind.DiastolicBp => new VitalReading(kind, Math.Round(value), "mmHg", effectiveAt),
            VitalKind.SpO2 => new VitalReading(kind, Math.Round(value, 1), "%", effectiveAt),
            _ => new VitalReading(kind, Math.Round(value, 1), "/min", effectiveAt)
        };
    }

    // True for UCUM [degF] or a display unit mentioning Fahrenheit
    private static bool IsFahrenheit(Quantity quantity) =>
        string.Equals(quantity.Code, "[degF]", StringComparison.OrdinalIgnoreCase)
        || (quantity.Unit?.Contains('F', StringComparison.OrdinalIgnoreCase) ?? false) && !(quantity.Unit?.Contains("Cel", StringComparison.OrdinalIgnoreCase) ?? false);

    // All LOINC codes of a CodeableConcept
    private static IEnumerable<string> LoincCodes(CodeableConcept? concept) =>
        concept?.Coding.Where(coding => coding.System == Loinc && coding.Code is not null).Select(coding => coding.Code) ?? [];

    // effective[x] (dateTime or period.start), falling back to issued
    private static DateTimeOffset? EffectiveTime(Observation observation)
    {
        var text = observation.Effective switch
        {
            FhirDateTime dateTime => dateTime.Value,
            Period period => period.Start,
            _ => null
        };
        if (text is not null && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return observation.Issued;
    }

    // ── Conditions & medications ────────────────────────────────────────────────

    /// <summary>Maps a Condition to its display row.</summary>
    public static ChallengeCondition ToCondition(Condition condition) => new(
        Display: condition.Code?.Text ?? condition.Code?.Coding.FirstOrDefault()?.Display ?? "Unnamed condition",
        Code: condition.Code?.Coding.FirstOrDefault()?.Code,
        Onset: condition.Onset switch
        {
            FhirDateTime dateTime => dateTime.Value,
            Period period => period.Start,
            FhirString text => text.Value,
            _ => condition.RecordedDate
        },
        Severity: condition.Severity?.Text ?? condition.Severity?.Coding.FirstOrDefault()?.Display);

    /// <summary>Maps a MedicationRequest to its display row.</summary>
    public static ChallengeMedication ToMedication(MedicationRequest request) => new(
        Name: request.Medication switch
        {
            CodeableConcept concept => concept.Text ?? concept.Coding.FirstOrDefault()?.Display ?? "Unnamed medication",
            ResourceReference reference => reference.Display ?? "Medication",
            _ => "Unnamed medication"
        },
        DosageText: request.DosageInstruction.FirstOrDefault()?.Text,
        AuthoredOn: request.AuthoredOn,
        Requester: request.Requester?.Display);
}
