using System.Globalization;
using Hl7.Fhir.Model;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Demo data for the FHIR challenge: 16 invented patients spanning every NEWS2 band,
/// each with a 6-point vital-sign history, active conditions (SNOMED CT) and active
/// medication requests (RxNorm ingredient codes).
///
/// Idempotency: every resource carries meta.tag urn:hcms:challenge|demo-seed and a
/// stable identifier, and is posted as a conditional create (ifNoneExist), so running
/// the seeder twice never duplicates anything. Untagged resources are never touched.
/// All people here are fictional.
/// </summary>
public static class ChallengeDemoSeed
{
    // ── Tagging & identifiers ──
    public const string TagSystem = "urn:hcms:challenge";
    public const string TagCode = "demo-seed";
    public const string IdentifierSystem = "urn:hcms:challenge:seed";

    // ── Terminology systems ──
    private const string Snomed = "http://snomed.info/sct";
    private const string RxNorm = "http://www.nlm.nih.gov/research/umls/rxnorm";
    private const string Ucum = "http://unitsofmeasure.org";
    private const string ObservationCategory = "http://terminology.hl7.org/CodeSystem/observation-category";
    private const string ConditionClinical = "http://terminology.hl7.org/CodeSystem/condition-clinical";
    private const string ConditionVerification = "http://terminology.hl7.org/CodeSystem/condition-ver-status";

    // ── History shape: hours before "now" for each reading set (last = latest) ──
    private static readonly int[] HistoryHoursAgo = [60, 48, 36, 24, 12, 1];

    // Baseline "well" vitals the history trends from towards each patient's latest values
    private static readonly SeedVitals Baseline = new(16, 97, 125, 78, 78, 36.8m);

    /// <summary>Latest vital values for a seed patient (SpO₂ may be absent to demo a partial score).</summary>
    public sealed record SeedVitals(int RespiratoryRate, int? SpO2, int Systolic, int Diastolic, int HeartRate, decimal Temperature);

    /// <summary>A seed condition (SNOMED CT).</summary>
    public sealed record SeedCondition(string Code, string Display, int OnsetDaysAgo);

    /// <summary>A seed medication (RxNorm ingredient code) with free-text product and dosage.</summary>
    public sealed record SeedMedication(string RxNormCode, string Ingredient, string Product, string Dosage);

    /// <summary>One invented demo patient.</summary>
    public sealed record SeedPatient(
        string SeedId, string Given, string Family, string Gender, string BirthDate,
        SeedVitals Latest, SeedCondition[] Conditions, SeedMedication[] Medications);

    // ── Reusable medications ──
    private static readonly SeedMedication Amoxicillin = new("723", "amoxicillin", "Amoxicillin 500 mg capsule", "500 mg three times daily, oral");
    private static readonly SeedMedication Albuterol = new("435", "albuterol", "Salbutamol 100 mcg inhaler", "2 puffs as needed");
    private static readonly SeedMedication Nitrofurantoin = new("7454", "nitrofurantoin", "Nitrofurantoin 100 mg capsule", "100 mg twice daily, oral");
    private static readonly SeedMedication Ceftriaxone = new("2193", "ceftriaxone", "Ceftriaxone 2 g injection", "2 g once daily, IV");
    private static readonly SeedMedication InsulinGlargine = new("274783", "insulin glargine", "Insulin glargine 100 units/mL", "18 units at night, subcutaneous");
    private static readonly SeedMedication Metformin = new("6809", "metformin", "Metformin 1 g tablet", "1 g twice daily, oral");
    private static readonly SeedMedication Lisinopril = new("29046", "lisinopril", "Lisinopril 10 mg tablet", "10 mg once daily, oral");
    private static readonly SeedMedication Oseltamivir = new("260101", "oseltamivir", "Oseltamivir 75 mg capsule", "75 mg twice daily for 5 days");
    private static readonly SeedMedication Acetaminophen = new("161", "acetaminophen", "Paracetamol 1 g tablet", "1 g every 6 hours as needed");
    private static readonly SeedMedication Furosemide = new("4603", "furosemide", "Furosemide 40 mg tablet", "40 mg once daily, oral");
    private static readonly SeedMedication Apixaban = new("1364430", "apixaban", "Apixaban 5 mg tablet", "5 mg twice daily, oral");
    private static readonly SeedMedication Levothyroxine = new("10582", "levothyroxine", "Levothyroxine 100 mcg tablet", "100 mcg once daily, oral");
    private static readonly SeedMedication Amlodipine = new("17767", "amlodipine", "Amlodipine 5 mg tablet", "5 mg once daily, oral");
    private static readonly SeedMedication Cephalexin = new("2231", "cephalexin", "Cefalexin 500 mg capsule", "500 mg four times daily, oral");
    private static readonly SeedMedication Enoxaparin = new("67108", "enoxaparin", "Enoxaparin 40 mg injection", "40 mg once daily, subcutaneous");
    private static readonly SeedMedication Morphine = new("7052", "morphine", "Morphine sulfate 10 mg/5 mL oral solution", "2.5–5 mg every 4 hours as needed");
    private static readonly SeedMedication Prednisolone = new("8638", "prednisolone", "Prednisolone 5 mg tablet", "30 mg once daily for 5 days");

    /// <summary>The 16 demo patients. Comments show the expected NEWS2 total and band.</summary>
    public static readonly IReadOnlyList<SeedPatient> Patients =
    [
        // ── High (≥7) ──
        new("demo-01", "Amara", "Okafor", "female", "1948-03-02", new(26, 91, 96, 60, 118, 38.6m),   // 11 High
            [new("233604007", "Pneumonia", 3), new("13645005", "Chronic obstructive pulmonary disease", 2400)],
            [Amoxicillin, Albuterol]),
        new("demo-02", "Grace", "Whitfield", "female", "1939-09-14", new(24, 92, 102, 62, 112, 39.3m), // 10 High
            [new("68566005", "Urinary tract infection", 2), new("52448006", "Dementia", 1500)],
            [Nitrofurantoin, Acetaminophen]),
        new("demo-03", "Benjamin", "Hartley", "male", "1952-06-11", new(28, 89, 88, 52, 134, 39.6m),   // 14 High
            [new("91302008", "Sepsis", 1), new("44054006", "Type 2 diabetes mellitus", 5000)],
            [Ceftriaxone, InsulinGlargine, Metformin]),
        new("demo-04", "Kwame", "Boateng", "male", "1958-03-15", new(25, null, 92, 58, 122, 38.9m),    // 8 High, partial (no SpO₂)
            [new("840539006", "COVID-19", 4)],
            [Prednisolone, Enoxaparin]),

        // ── Medium (5–6) ──
        new("demo-05", "Daniel", "Reyes", "male", "1971-07-19", new(22, 94, 108, 70, 96, 37.9m),       // 5 Medium
            [new("44054006", "Type 2 diabetes mellitus", 3000), new("38341003", "Hypertension", 2000)],
            [Metformin, Lisinopril]),
        new("demo-06", "Fatima", "Al-Sayed", "female", "1977-02-11", new(21, 93, 112, 72, 92, 38.4m),  // 6 Medium
            [new("6142004", "Influenza", 2)],
            [Oseltamivir, Acetaminophen]),
        new("demo-07", "Ravi", "Iyer", "male", "1960-12-01", new(18, 95, 100, 64, 104, 38.3m),         // 5 Medium
            [new("14669001", "Acute kidney injury", 2), new("38341003", "Hypertension", 4000)],
            [Acetaminophen]),

        // ── Low-medium (a single parameter scoring 3) ──
        new("demo-08", "Tomasz", "Kowalski", "male", "1955-01-23", new(18, 97, 88, 54, 84, 36.5m),     // 3 LowMedium (SBP)
            [new("84114007", "Heart failure", 1800), new("49436004", "Atrial fibrillation", 1800)],
            [Furosemide, Apixaban]),
        new("demo-09", "Ingrid", "Svensson", "female", "1944-05-30", new(16, 96, 128, 76, 38, 36.4m),  // 3 LowMedium (HR)
            [new("40930008", "Hypothyroidism", 6000)],
            [Levothyroxine]),

        // ── Low (0–4) ──
        new("demo-10", "Priya", "Nair", "female", "1990-11-05", new(16, 98, 124, 78, 72, 36.8m),       // 0 Low
            [new("195967001", "Asthma", 9000)],
            [Albuterol]),
        new("demo-11", "Samuel", "Mensah", "male", "1984-04-30", new(14, 96, 132, 84, 64, 36.9m),      // 0 Low
            [new("38341003", "Hypertension", 1200)],
            [Amlodipine]),
        new("demo-12", "Lucia", "Ferreira", "female", "1966-12-08", new(20, 95, 118, 76, 102, 38.2m),  // 3 Low
            [new("128045006", "Cellulitis", 3)],
            [Cephalexin]),
        new("demo-13", "Hiro", "Tanaka", "male", "2001-06-17", new(12, 99, 120, 74, 58, 36.6m),        // 0 Low, no problems/meds
            [], []),
        new("demo-14", "Noah", "Patel", "male", "1950-10-29", new(10, 96, 140, 88, 48, 35.8m),         // 3 Low
            [new("40930008", "Hypothyroidism", 4000)],
            [Levothyroxine]),
        new("demo-15", "Chloe", "Dubois", "female", "1998-08-21", new(17, 97, 115, 70, 88, 37.4m),     // 0 Low
            [new("25374005", "Gastroenteritis", 1)],
            [Acetaminophen]),
        new("demo-16", "Elena", "Petrova", "female", "1935-01-07", new(19, 94, 104, 66, 98, 37.2m),    // 3 Low
            [new("5913000", "Fracture of neck of femur", 2)],
            [Morphine, Enoxaparin]),
    ];

    // ── Transactions ────────────────────────────────────────────────────────────

    /// <summary>
    /// Transaction for a NEW seed patient: Patient + 6-point vitals history +
    /// conditions + medications. Every entry is a conditional create.
    /// </summary>
    public static Bundle BuildNewPatientTransaction(SeedPatient seed, DateTimeOffset now)
    {
        var bundle = new Bundle { Type = Bundle.BundleType.Transaction };
        var patientUrn = $"urn:uuid:{Guid.NewGuid()}";
        var hour = TruncateToHour(now);

        AddConditionalCreate(bundle, BuildPatient(seed), seed.SeedId, "Patient", patientUrn);

        for (var point = 0; point < HistoryHoursAgo.Length; point++)
        {
            var fraction = (decimal)point / (HistoryHoursAgo.Length - 1);
            var vitals = Interpolate(Baseline, seed.Latest, fraction);
            AddVitalSet(bundle, seed.SeedId, patientUrn, vitals, hour.AddHours(-HistoryHoursAgo[point]));
        }

        for (var index = 0; index < seed.Conditions.Length; index++)
        {
            var identifier = $"{seed.SeedId}-condition-{index + 1}";
            AddConditionalCreate(bundle, BuildCondition(seed.Conditions[index], identifier, patientUrn, now), identifier, "Condition");
        }

        for (var index = 0; index < seed.Medications.Length; index++)
        {
            var identifier = $"{seed.SeedId}-medication-{index + 1}";
            AddConditionalCreate(bundle, BuildMedication(seed.Medications[index], identifier, patientUrn, now), identifier, "MedicationRequest");
        }

        return bundle;
    }

    /// <summary>
    /// Transaction adding one reading set (the patient's latest values) for the
    /// current hour to each already-seeded patient, so the demo never looks stale.
    /// </summary>
    public static Bundle BuildTopUpTransaction(IEnumerable<SeedPatient> seeds, IReadOnlyDictionary<string, string> serverIdsBySeedId, DateTimeOffset now)
    {
        var bundle = new Bundle { Type = Bundle.BundleType.Transaction };
        var hour = TruncateToHour(now);
        foreach (var seed in seeds)
            AddVitalSet(bundle, seed.SeedId, $"Patient/{serverIdsBySeedId[seed.SeedId]}", seed.Latest, hour);
        return bundle;
    }

    // ── Resource builders ───────────────────────────────────────────────────────

    // Adds an entry: POST {type} with ifNoneExist=identifier={system}|{value}
    private static void AddConditionalCreate(Bundle bundle, Resource resource, string identifier, string resourceType, string? fullUrl = null)
    {
        bundle.Entry.Add(new Bundle.EntryComponent
        {
            FullUrl = fullUrl ?? $"urn:uuid:{Guid.NewGuid()}",
            Resource = resource,
            Request = new Bundle.RequestComponent
            {
                Method = Bundle.HTTPVerb.POST,
                Url = resourceType,
                IfNoneExist = $"identifier={IdentifierSystem}|{identifier}"
            }
        });
    }

    // Common meta: the demo-seed tag that marks everything this seeder owns
    private static Meta SeedMeta() => new() { Tag = [new Coding(TagSystem, TagCode, "HCMS challenge demo seed")] };

    private static Identifier SeedIdentifier(string value) => new(IdentifierSystem, value);

    private static Patient BuildPatient(SeedPatient seed) => new()
    {
        Meta = SeedMeta(),
        Identifier = [SeedIdentifier(seed.SeedId)],
        Name = [new HumanName { Use = HumanName.NameUse.Official, Family = seed.Family, Given = [seed.Given] }],
        Gender = ChallengeFhirMapper.CodeToGender(seed.Gender),
        BirthDate = seed.BirthDate,
    };

    // Adds BP panel + HR + RR + temperature (+ SpO₂ when present) at one timestamp
    private static void AddVitalSet(Bundle bundle, string seedId, string patientReference, SeedVitals vitals, DateTimeOffset effectiveAt)
    {
        var stamp = effectiveAt.UtcDateTime.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);

        void Add(string kind, Observation observation)
        {
            var identifier = $"{seedId}-{kind}-{stamp}";
            observation.Meta = SeedMeta();
            observation.Identifier = [SeedIdentifier(identifier)];
            observation.Status = ObservationStatus.Final;
            observation.Category = [new CodeableConcept(ObservationCategory, "vital-signs", "Vital Signs")];
            observation.Subject = new ResourceReference(patientReference);
            observation.Effective = new FhirDateTime(effectiveAt.ToUniversalTime());
            AddConditionalCreate(bundle, observation, identifier, "Observation");
        }

        Add("bp", new Observation
        {
            Code = Loinc(ChallengeFhirMapper.BpPanel, "Blood pressure panel with all children optional"),
            Component =
            [
                new Observation.ComponentComponent { Code = Loinc(ChallengeFhirMapper.Systolic, "Systolic blood pressure"), Value = Quantity(vitals.Systolic, "mmHg", "mm[Hg]") },
                new Observation.ComponentComponent { Code = Loinc(ChallengeFhirMapper.Diastolic, "Diastolic blood pressure"), Value = Quantity(vitals.Diastolic, "mmHg", "mm[Hg]") },
            ]
        });
        Add("hr", new Observation { Code = Loinc(ChallengeFhirMapper.HeartRate, "Heart rate"), Value = Quantity(vitals.HeartRate, "/min", "/min") });
        Add("rr", new Observation { Code = Loinc(ChallengeFhirMapper.RespiratoryRate, "Respiratory rate"), Value = Quantity(vitals.RespiratoryRate, "/min", "/min") });
        Add("temp", new Observation { Code = Loinc(ChallengeFhirMapper.BodyTemperature, "Body temperature"), Value = Quantity(vitals.Temperature, "°C", "Cel") });
        if (vitals.SpO2 is { } spo2)
            Add("spo2", new Observation { Code = Loinc(ChallengeFhirMapper.SpO2, "Oxygen saturation in Arterial blood by Pulse oximetry"), Value = Quantity(spo2, "%", "%") });
    }

    private static Condition BuildCondition(SeedCondition seed, string identifier, string patientReference, DateTimeOffset now) => new()
    {
        Meta = SeedMeta(),
        Identifier = [SeedIdentifier(identifier)],
        ClinicalStatus = new CodeableConcept(ConditionClinical, "active", "Active"),
        VerificationStatus = new CodeableConcept(ConditionVerification, "confirmed", "Confirmed"),
        Code = new CodeableConcept(Snomed, seed.Code, seed.Display, seed.Display),
        Subject = new ResourceReference(patientReference),
        Onset = new FhirDateTime(now.AddDays(-seed.OnsetDaysAgo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
    };

    private static MedicationRequest BuildMedication(SeedMedication seed, string identifier, string patientReference, DateTimeOffset now) => new()
    {
        Meta = SeedMeta(),
        Identifier = [SeedIdentifier(identifier)],
        Status = MedicationRequest.MedicationrequestStatus.Active,
        Intent = MedicationRequest.MedicationRequestIntent.Order,
        Medication = new CodeableConcept(RxNorm, seed.RxNormCode, seed.Ingredient, seed.Product),
        Subject = new ResourceReference(patientReference),
        AuthoredOn = now.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DosageInstruction = [new Dosage { Text = seed.Dosage }],
        Requester = new ResourceReference { Display = "Dr. Demo Clinician" },
    };

    // ── Small helpers ───────────────────────────────────────────────────────────

    private static CodeableConcept Loinc(string code, string display) => new(ChallengeFhirMapper.Loinc, code, display, display);

    private static Quantity Quantity(decimal value, string unit, string ucumCode) => new()
    {
        Value = value, Unit = unit, System = Ucum, Code = ucumCode
    };

    private static DateTimeOffset TruncateToHour(DateTimeOffset value) =>
        new(value.Year, value.Month, value.Day, value.Hour, 0, 0, value.Offset);

    // Linear trend from baseline (fraction 0) to latest (fraction 1); latest is exact
    private static SeedVitals Interpolate(SeedVitals from, SeedVitals to, decimal fraction)
    {
        int Mix(int a, int b) => (int)Math.Round(a + (b - a) * fraction);
        return new SeedVitals(
            Mix(from.RespiratoryRate, to.RespiratoryRate),
            to.SpO2 is null ? null : Mix(from.SpO2!.Value, to.SpO2.Value),
            Mix(from.Systolic, to.Systolic),
            Mix(from.Diastolic, to.Diastolic),
            Mix(from.HeartRate, to.HeartRate),
            Math.Round(from.Temperature + (to.Temperature - from.Temperature) * fraction, 1));
    }
}
