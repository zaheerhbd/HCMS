using FluentValidation;
using FluentValidation.Results;
using HCM.Application.CaseNotes.DataHandlers;
using HCM.Application.CaseNotes.DTOs;
using HCM.Application.Cases.DataHandlers;
using HCM.Application.Cases.DTOs;
using HCM.Application.CaseVitals.DataHandlers;
using HCM.Application.Challenge.DTOs;
using HCM.Application.Interfaces;
using HCM.Application.Patients.DataHandlers;
using HCM.Application.Patients.DTOs;
using HCM.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.Challenge.DataHandlers;

/// <summary>
/// Implements "Open HCMS case" by reusing the existing HCMS DataHandlers
/// (patients, cases, case notes) — the same ones the FHIR bundle importer uses.
/// </summary>
public sealed class ChallengeCaseDataHandler : IChallengeCaseDataHandler
{
    private readonly IChallengePatientDataHandler _challenge;
    private readonly IPatientDataHandler _patients;
    private readonly ICaseDataHandler _cases;
    private readonly ICaseNoteDataHandler _notes;
    private readonly ICaseVitalsDataHandler _vitals;
    private readonly IApplicationDbContext _db;
    private readonly TimeProvider _clock;

    public ChallengeCaseDataHandler(
        IChallengePatientDataHandler challenge,
        IPatientDataHandler patients,
        ICaseDataHandler cases,
        ICaseNoteDataHandler notes,
        ICaseVitalsDataHandler vitals,
        IApplicationDbContext db,
        TimeProvider clock)
    {
        _challenge = challenge;
        _patients = patients;
        _cases = cases;
        _notes = notes;
        _vitals = vitals;
        _db = db;
        _clock = clock;
    }

    /// <inheritdoc />
    public async Task<OpenHcmsCaseResultDto> OpenHcmsCaseAsync(string challengePatientId, Guid userId, CancellationToken ct = default)
    {
        // 1. Read the latest data from the FHIR server (one batch, possibly cached)
        var summary = await _challenge.GetSummaryAsync(challengePatientId, ct);
        var patient = summary.Demographics;
        var firstName = patient.GivenNames.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(patient.Family) || patient.BirthDate is null)
            throw new ValidationException("Patient incomplete.",
                [new ValidationFailure(string.Empty, "The patient needs a given name, family name and date of birth before a case can be opened.")]);

        var dateOfBirth = DateOnly.Parse(patient.BirthDate).ToDateTime(TimeOnly.MinValue);

        // 2. Reuse an existing active HCMS patient with the same name + DOB (avoids duplicates on repeat clicks)
        var existingMrn = await _db.Patients
            .Where(p => p.IsActive && p.FirstName == firstName && p.LastName == patient.Family && p.DateOfBirth == dateOfBirth)
            .Select(p => p.MRN)
            .FirstOrDefaultAsync(ct);

        var mrn = existingMrn ?? (await _patients.CreatePatientAsync(new CreatePatientDto
        {
            FirstName = firstName,
            LastName = patient.Family,
            DateOfBirth = dateOfBirth,
            Gender = ToHcmsGender(patient.Gender),
        }, userId, ct)).MRN;

        // 3. Open a case (default case type) assigned to the caller
        var caseTypeId = await _db.CaseTypes.OrderBy(type => type.Id).Select(type => (int?)type.Id).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("No case types are configured.");
        var createdCase = await _cases.CreateCaseAsync(mrn, new CreateCaseDto
        {
            CaseTypeId = caseTypeId,
            Notes = $"Opened from EHR Connect (FHIR patient {patient.Id})."
        }, userId, userId, ct);

        // 4. First note = SBAR handoff (vitals, NEWS2, problems, medications)
        var handoff = ChallengeHandoffFormatter.Format(summary, _clock.GetUtcNow());
        await _notes.AddNoteAsync(createdCase.CaseNumber, new CreateCaseNoteDto { Content = handoff }, userId, ct);

        // 5. Copy the vitals the user was looking at (latest 10 per vital) into the case,
        //    so the case keeps them even if the external server changes later
        var vitalsCopied = await _vitals.ImportReadingsAsync(
            createdCase.CaseNumber, VitalsPresenter.ToReadings(summary.Vitals), VitalSignSource.EhrConnect, userId, ct);

        return new OpenHcmsCaseResultDto(mrn, createdCase.CaseNumber, existingMrn is not null, vitalsCopied);
    }

    // FHIR gender code → HCMS gender vocabulary (same mapping as the FHIR importer)
    private static string ToHcmsGender(string? fhirGender) => fhirGender switch
    {
        "male" => "Male",
        "female" => "Female",
        "other" => "NonBinary",
        _ => "Prefer Not to Say"
    };
}
