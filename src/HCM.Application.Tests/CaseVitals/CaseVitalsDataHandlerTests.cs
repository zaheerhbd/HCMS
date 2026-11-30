using FluentAssertions;
using FluentValidation;
using HCM.Application.CaseVitals.DataHandlers;
using HCM.Application.Tests.Helpers;
using HCM.Domain.Challenge;
using HCM.Domain.Entities;
using HCM.Infrastructure.Persistence;
using Xunit;

namespace HCM.Application.Tests.CaseVitals;

public class CaseVitalsDataHandlerTests
{
    private const string CaseNumber = "CASE-2026-00042";
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    // ===== Test data helpers =====

    private static async Task<ApplicationDbContext> NewDbWithCaseAsync()
    {
        var db = TestDbContextFactory.Create();
        db.Cases.Add(new Case { Id = Guid.NewGuid(), CaseNumber = CaseNumber, PatientId = Guid.NewGuid(), CaseTypeId = 1, IsActive = true });
        await db.SaveChangesAsync();
        return db;
    }

    private static CaseVitalsDataHandler NewHandler(ApplicationDbContext db) => new(db, new FixedTimeProvider(Now));

    // A full set of five NEWS2 inputs (plus diastolic) taken at one time
    private static List<VitalReading> FullSet(DateTimeOffset at, decimal respiratoryRate = 16, decimal spO2 = 97) =>
    [
        new(VitalKind.SystolicBp, 122, "mmHg", at), new(VitalKind.DiastolicBp, 78, "mmHg", at),
        new(VitalKind.HeartRate, 74, "/min", at), new(VitalKind.RespiratoryRate, respiratoryRate, "/min", at),
        new(VitalKind.Temperature, 36.8m, "°C", at), new(VitalKind.SpO2, spO2, "%", at)
    ];

    // ===== Import =====

    [Fact]
    public async Task ImportReadingsAsync_SavesReadingsWithSourceAndUser()
    {
        await using var db = await NewDbWithCaseAsync();
        var userId = Guid.NewGuid();

        var added = await NewHandler(db).ImportReadingsAsync(CaseNumber, FullSet(Now.AddHours(-1)), VitalSignSource.EhrConnect, userId);

        added.Should().Be(6);
        db.CaseVitalSigns.Should().HaveCount(6)
            .And.OnlyContain(v => v.Source == VitalSignSource.EhrConnect && v.CreatedBy == userId);
    }

    [Fact]
    public async Task ImportReadingsAsync_SameReadingsTwice_DoesNotDuplicate()
    {
        await using var db = await NewDbWithCaseAsync();
        var handler = NewHandler(db);
        var readings = FullSet(Now.AddHours(-1));

        await handler.ImportReadingsAsync(CaseNumber, readings, VitalSignSource.EhrConnect, null);
        var secondTime = await handler.ImportReadingsAsync(CaseNumber, readings, VitalSignSource.EhrConnect, null);

        secondTime.Should().Be(0);
        db.CaseVitalSigns.Should().HaveCount(6);
    }

    [Fact]
    public async Task ImportReadingsAsync_UnknownSource_ThrowsValidationException()
    {
        await using var db = await NewDbWithCaseAsync();

        await NewHandler(db).Invoking(h => h.ImportReadingsAsync(CaseNumber, FullSet(Now), "Spreadsheet", null))
            .Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task ImportReadingsAsync_UnknownCase_ThrowsKeyNotFound()
    {
        await using var db = await NewDbWithCaseAsync();

        await NewHandler(db).Invoking(h => h.ImportReadingsAsync("CASE-2026-99999", FullSet(Now), VitalSignSource.EhrConnect, null))
            .Should().ThrowAsync<KeyNotFoundException>();
    }

    // ===== Read =====

    [Fact]
    public async Task GetVitalsAsync_NoReadings_ReturnsEmptyTrendsAndNoScore()
    {
        await using var db = await NewDbWithCaseAsync();

        var result = await NewHandler(db).GetVitalsAsync(CaseNumber);

        result.ReadingCount.Should().Be(0);
        result.News2.Should().BeNull();
        result.LastVitalsAt.Should().BeNull();
        result.Vitals.HeartRate.Latest.Should().BeNull();
    }

    [Fact]
    public async Task GetVitalsAsync_UsesNewestReadingsForLatestAndNews2()
    {
        await using var db = await NewDbWithCaseAsync();
        var handler = NewHandler(db);
        await handler.ImportReadingsAsync(CaseNumber, FullSet(Now.AddHours(-8)), VitalSignSource.DemoSeed, null);
        // Newer set: RR 26 (3 points) and SpO₂ 91 (3 points) → total 6, Medium
        await handler.ImportReadingsAsync(CaseNumber, FullSet(Now.AddHours(-2), respiratoryRate: 26, spO2: 91), VitalSignSource.EhrConnect, null);

        var result = await handler.GetVitalsAsync(CaseNumber);

        result.ReadingCount.Should().Be(12);
        result.Vitals.RespiratoryRate.Latest!.Value.Should().Be(26);
        result.Vitals.RespiratoryRate.Series.Should().HaveCount(2);
        result.News2!.Total.Should().Be(6);
        result.News2.Band.Should().Be("Medium");
        result.News2.IsStale.Should().BeFalse();
        result.LastVitalsAt.Should().Be(Now.AddHours(-2));
        result.Sources.Should().BeEquivalentTo([VitalSignSource.DemoSeed, VitalSignSource.EhrConnect]);
    }

    [Fact]
    public async Task GetVitalsAsync_OldReadings_FlagsNews2AsStale()
    {
        await using var db = await NewDbWithCaseAsync();
        var handler = NewHandler(db);
        await handler.ImportReadingsAsync(CaseNumber, FullSet(Now.AddDays(-3)), VitalSignSource.DemoSeed, null);

        var result = await handler.GetVitalsAsync(CaseNumber);

        result.News2!.IsStale.Should().BeTrue();
    }
}
