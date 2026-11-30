using FluentValidation;
using HCM.Application.CaseVitals.DTOs;
using HCM.Application.Challenge;
using HCM.Application.Interfaces;
using HCM.Domain.Challenge;
using HCM.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HCM.Application.CaseVitals.DataHandlers;

// Reads and stores the vital signs recorded against an HCMS case.
// Readings are append-only; nothing here edits or deletes them.
public class CaseVitalsDataHandler : ICaseVitalsDataHandler
{
    private static readonly HashSet<string> AllowedSources = [VitalSignSource.EhrConnect, VitalSignSource.DemoSeed];

    private readonly IApplicationDbContext _db;
    private readonly TimeProvider _clock;

    public CaseVitalsDataHandler(IApplicationDbContext db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // Loads every reading for the case and builds tiles, trends and NEWS2.
    // Input: case number. Returns: CaseVitalsDto (empty trends when no readings).
    public async Task<CaseVitalsDto> GetVitalsAsync(string caseNumber, CancellationToken ct = default)
    {
        var caseId = await FindCaseIdAsync(caseNumber, ct);

        var rows = await _db.CaseVitalSigns
            .AsNoTracking()
            .Where(v => v.CaseId == caseId)
            .Select(v => new { v.Kind, v.Value, v.Unit, v.EffectiveAt, v.Source })
            .ToListAsync(ct);

        // Rows with an unknown kind (shouldn't happen) are ignored rather than failing the screen
        var readings = rows
            .Select(row => Enum.TryParse<VitalKind>(row.Kind, out var kind)
                ? new VitalReading(kind, row.Value, row.Unit, AsUtc(row.EffectiveAt))
                : null)
            .OfType<VitalReading>()
            .ToList();

        var latest = LatestVitals.FromReadings(readings);
        return new CaseVitalsDto(
            VitalsPresenter.ToVitalsDto(readings),
            VitalsPresenter.ToNews2Dto(News2Calculator.Calculate(latest), _clock.GetUtcNow()),
            latest.MostRecentAt,
            readings.Count,
            rows.Select(row => row.Source).Distinct().OrderBy(source => source).ToList());
    }

    // Saves new readings for the case; a reading already stored (same kind and time) is skipped,
    // so importing the same vitals twice doesn't duplicate them.
    public async Task<int> ImportReadingsAsync(string caseNumber, IReadOnlyList<VitalReading> readings, string source, Guid? userId, CancellationToken ct = default)
    {
        if (!AllowedSources.Contains(source))
            throw new ValidationException($"Unknown vitals source '{source}'.");

        var caseId = await FindCaseIdAsync(caseNumber, ct);
        if (readings.Count == 0) return 0;

        var existing = (await _db.CaseVitalSigns
                .Where(v => v.CaseId == caseId)
                .Select(v => new { v.Kind, v.EffectiveAt })
                .ToListAsync(ct))
            .Select(v => (v.Kind, v.EffectiveAt))
            .ToHashSet();

        var now = _clock.GetUtcNow().UtcDateTime;
        var added = 0;
        foreach (var reading in readings)
        {
            var key = (reading.Kind.ToString(), reading.EffectiveAt.UtcDateTime);
            if (!existing.Add(key)) continue;   // already stored, or a duplicate within this batch

            _db.CaseVitalSigns.Add(new CaseVitalSign
            {
                CaseId = caseId,
                Kind = key.Item1,
                Value = reading.Value,
                Unit = reading.Unit,
                EffectiveAt = key.Item2,
                Source = source,
                CreatedBy = userId,
                CreatedAt = now
            });
            added++;
        }

        if (added > 0)
            await _db.SaveChangesAsync(ct);
        return added;
    }

    // ===== Helpers =====

    private async Task<Guid> FindCaseIdAsync(string caseNumber, CancellationToken ct) =>
        await _db.Cases
            .Where(c => c.CaseNumber == caseNumber && c.IsActive)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct)
        ?? throw new KeyNotFoundException($"Case {caseNumber} not found.");

    // SQL Server returns DateTime with Kind=Unspecified; the stored values are UTC
    private static DateTimeOffset AsUtc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
