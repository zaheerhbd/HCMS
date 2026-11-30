namespace HCM.Domain.Entities;

// One measured vital sign (e.g. heart rate 92 /min at 08:00) recorded against a case.
// Readings are append-only: they are copied in from an external EHR or seeded, never edited.
public class CaseVitalSign
{
    public Guid Id { get; set; }
    public Guid CaseId { get; set; }

    // VitalKind name: SystolicBp, DiastolicBp, HeartRate, RespiratoryRate, Temperature, SpO2
    public string Kind { get; set; } = null!;
    public decimal Value { get; set; }
    public string Unit { get; set; } = null!;          // mmHg, /min, °C, %
    public DateTime EffectiveAt { get; set; }           // when it was measured (UTC)

    // Where the reading came from (see VitalSignSource)
    public string Source { get; set; } = null!;
    public Guid? CreatedBy { get; set; }                // null for seeded data
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation properties
    public virtual Case Case { get; set; } = null!;
}

// Allowed values for CaseVitalSign.Source
public static class VitalSignSource
{
    public const string EhrConnect = "EHR Connect";   // copied from the external FHIR server when the case was opened
    public const string DemoSeed = "Demo seed";       // synthetic data added by the database seeder
}
