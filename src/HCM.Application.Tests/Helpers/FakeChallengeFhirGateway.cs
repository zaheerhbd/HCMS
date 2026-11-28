using HCM.Application.Challenge.Models;
using HCM.Application.Common.Exceptions;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;

namespace HCM.Application.Tests.Helpers;

// In-memory stand-in for the external FHIR server; counts calls so tests can assert
// round trips and caching.
public sealed class FakeChallengeFhirGateway : IChallengeFhirGateway
{
    public Dictionary<string, ChallengePatientRecord> Patients { get; } = new();
    public Dictionary<string, List<VitalReading>> Vitals { get; } = new();
    public List<ChallengeCondition> Conditions { get; } = [];
    public List<ChallengeMedication> Medications { get; } = [];

    public int SearchCalls { get; private set; }
    public int RecentVitalsCalls { get; private set; }
    public int SummaryCalls { get; private set; }
    public List<string> LastRecentVitalsIds { get; private set; } = [];
    public string? LastExpectedVersion { get; private set; }
    public ChallengePatientWrite? LastWrite { get; private set; }

    public ChallengePatientRecord Add(string id, string family, string given = "Test", string version = "1", string gender = "female", string birthDate = "1980-05-06")
    {
        var record = new ChallengePatientRecord(id, version, [given], family, gender, DateOnly.Parse(birthDate));
        Patients[id] = record;
        return record;
    }

    public Task<ChallengePatientPage> SearchPatientsAsync(string? name, int count, string? pageToken, CancellationToken ct = default)
    {
        SearchCalls++;
        var items = Patients.Values.Take(count).ToList();
        return Task.FromResult(new ChallengePatientPage(items, null, Patients.Count));
    }

    public Task<ChallengePatientRecord> GetPatientAsync(string id, CancellationToken ct = default) =>
        Patients.TryGetValue(id, out var patient) ? Task.FromResult(patient) : throw new KeyNotFoundException($"Patient {id} was not found.");

    public Task<ChallengePatientRecord> CreatePatientAsync(ChallengePatientWrite patient, CancellationToken ct = default)
    {
        LastWrite = patient;
        var record = new ChallengePatientRecord($"new-{Patients.Count + 1}", "1", patient.GivenNames, patient.Family, patient.Gender, patient.BirthDate);
        Patients[record.Id] = record;
        return Task.FromResult(record);
    }

    public Task<ChallengePatientRecord> UpdatePatientAsync(string id, ChallengePatientWrite patient, string expectedVersionId, CancellationToken ct = default)
    {
        LastWrite = patient;
        LastExpectedVersion = expectedVersionId;
        var current = Patients[id];
        if (current.VersionId != expectedVersionId)
            throw new ConcurrencyConflictException("changed", current.VersionId);
        var updated = new ChallengePatientRecord(id, (int.Parse(current.VersionId) + 1).ToString(), patient.GivenNames, patient.Family, patient.Gender, patient.BirthDate);
        Patients[id] = updated;
        return Task.FromResult(updated);
    }

    public Task<ChallengeClinicalBundle> GetClinicalSummaryAsync(string id, CancellationToken ct = default)
    {
        SummaryCalls++;
        return Task.FromResult(new ChallengeClinicalBundle(Patients[id], Vitals.GetValueOrDefault(id) ?? [], Conditions, Medications));
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<VitalReading>>> GetRecentVitalsAsync(IReadOnlyList<string> patientIds, CancellationToken ct = default)
    {
        RecentVitalsCalls++;
        LastRecentVitalsIds = patientIds.ToList();
        IReadOnlyDictionary<string, IReadOnlyList<VitalReading>> result =
            patientIds.ToDictionary(id => id, id => (IReadOnlyList<VitalReading>)(Vitals.GetValueOrDefault(id) ?? []));
        return Task.FromResult(result);
    }

    public Task<ChallengeSeedResult> SeedDemoDataAsync(DateTimeOffset now, CancellationToken ct = default) =>
        Task.FromResult(new ChallengeSeedResult(16, 10, 0));
}

// Fixed clock for deterministic date validation and staleness
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}
