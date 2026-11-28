using FluentAssertions;
using FluentValidation;
using HCM.Application.Challenge.DataHandlers;
using HCM.Application.Challenge.DTOs;
using HCM.Application.Common.Exceptions;
using HCM.Application.Tests.Helpers;
using HCM.Domain.Challenge;
using Microsoft.Extensions.Caching.Memory;

namespace HCM.Application.Tests.Challenge;

public class ChallengePatientDataHandlerTests
{
    // "Today" for every test: 2026-11-28 10:00 UTC
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeChallengeFhirGateway _gateway = new();
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly ChallengePatientDataHandler _sut;

    public ChallengePatientDataHandlerTests() =>
        _sut = new ChallengePatientDataHandler(_gateway, new MemoryCache(new MemoryCacheOptions()), _clock);

    private static SaveChallengePatientRequest Valid(string birthDate = "1985-04-12", string gender = "male") => new()
    {
        GivenNames = ["Zaheer"], Family = "Khan", Gender = gender, BirthDate = birthDate
    };

    // Asserts a ValidationException carries an error for the given field
    private static async Task ExpectFieldError(Func<Task> act, string field) =>
        (await act.Should().ThrowAsync<ValidationException>())
            .Which.Errors.Should().Contain(error => error.PropertyName == field);

    // ── Validation ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Create_ValidRequest_PassesTrimmedFieldsToGateway()
    {
        var created = await _sut.CreatePatientAsync(new SaveChallengePatientRequest
        {
            GivenNames = ["  Zaheer ", "", " Ahmed"], Family = " Khan ", Gender = "male", BirthDate = "1985-04-12"
        });

        _gateway.LastWrite!.GivenNames.Should().Equal("Zaheer", "Ahmed");
        _gateway.LastWrite.Family.Should().Be("Khan");
        created.DisplayName.Should().Be("Zaheer Ahmed Khan");
        created.Age.Should().Be(41);
    }

    [Fact]
    public async Task Create_BirthDateToday_IsAllowed() =>
        (await _sut.CreatePatientAsync(Valid(birthDate: "2026-11-28"))).BirthDate.Should().Be("2026-11-28");

    [Fact]
    public Task Create_BirthDateTomorrow_IsRejected() =>
        ExpectFieldError(() => _sut.CreatePatientAsync(Valid(birthDate: "2026-11-29")), "birthDate");

    [Fact]
    public async Task Create_BirthDate1900_IsAllowed() =>
        (await _sut.CreatePatientAsync(Valid(birthDate: "1900-01-01"))).BirthDate.Should().Be("1900-01-01");

    [Fact]
    public Task Create_BirthDateBefore1900_IsRejected() =>
        ExpectFieldError(() => _sut.CreatePatientAsync(Valid(birthDate: "1899-12-31")), "birthDate");

    [Theory]
    [InlineData("")]
    [InlineData("12/04/1985")]
    [InlineData("1985-02-30")]
    [InlineData("1985-04-12T00:00:00")]
    public Task Create_MalformedBirthDate_IsRejected(string birthDate) =>
        ExpectFieldError(() => _sut.CreatePatientAsync(Valid(birthDate: birthDate)), "birthDate");

    [Theory]
    [InlineData("male")] [InlineData("female")] [InlineData("other")] [InlineData("unknown")]
    public async Task Create_EachFhirGenderCode_IsAllowed(string gender) =>
        (await _sut.CreatePatientAsync(Valid(gender: gender))).Gender.Should().Be(gender);

    [Theory]
    [InlineData("Male")] [InlineData("M")] [InlineData("nonbinary")] [InlineData("")]
    public Task Create_NonFhirGender_IsRejected(string gender) =>
        ExpectFieldError(() => _sut.CreatePatientAsync(Valid(gender: gender)), "gender");

    [Fact]
    public Task Create_MissingFamily_IsRejected() =>
        ExpectFieldError(() => _sut.CreatePatientAsync(new SaveChallengePatientRequest { GivenNames = ["A"], Gender = "male", BirthDate = "1990-01-01" }), "family");

    [Fact]
    public Task Create_FamilyOver100Chars_IsRejected() =>
        ExpectFieldError(() => _sut.CreatePatientAsync(new SaveChallengePatientRequest { GivenNames = ["A"], Family = new string('x', 101), Gender = "male", BirthDate = "1990-01-01" }), "family");

    [Fact]
    public Task Create_NoGivenNames_IsRejected() =>
        ExpectFieldError(() => _sut.CreatePatientAsync(new SaveChallengePatientRequest { GivenNames = [" "], Family = "Khan", Gender = "male", BirthDate = "1990-01-01" }), "givenNames");

    [Fact]
    public async Task Create_SeveralInvalidFields_ReportsAllOfThem()
    {
        var exception = await FluentActions.Invoking(() => _sut.CreatePatientAsync(new SaveChallengePatientRequest()))
            .Should().ThrowAsync<ValidationException>();
        exception.Which.Errors.Select(error => error.PropertyName).Should().BeEquivalentTo(["givenNames", "family", "gender", "birthDate"]);
    }

    // ── Update / concurrency ────────────────────────────────────────────────────

    [Theory]
    [InlineData("W/\"3\"")]
    [InlineData("\"3\"")]
    [InlineData("3")]
    public async Task Update_IfMatchFormats_AreNormalised(string ifMatch)
    {
        _gateway.Add("p1", "Khan", version: "3");

        var updated = await _sut.UpdatePatientAsync("p1", Valid(), ifMatch);

        _gateway.LastExpectedVersion.Should().Be("3");
        updated.Version.Should().Be("4");
    }

    [Fact]
    public Task Update_WithoutVersion_IsRejected()
    {
        _gateway.Add("p1", "Khan");
        return ExpectFieldError(() => _sut.UpdatePatientAsync("p1", Valid(), null), "version");
    }

    [Fact]
    public async Task Update_StaleVersion_PropagatesConflict()
    {
        _gateway.Add("p1", "Khan", version: "5");

        await FluentActions.Invoking(() => _sut.UpdatePatientAsync("p1", Valid(), "W/\"4\""))
            .Should().ThrowAsync<ConcurrencyConflictException>();
    }

    [Theory]
    [InlineData("../Patient")]
    [InlineData("a b")]
    [InlineData("")]
    public Task Get_InvalidId_IsRejected(string id) =>
        ExpectFieldError(() => _sut.GetPatientAsync(id), "id");

    // ── List + risk (round trips and caching) ───────────────────────────────────

    [Fact]
    public async Task Search_ComputesRiskWithOneVitalsBatch_AndSortsPageByName()
    {
        _gateway.Add("p1", "Zeta");
        _gateway.Add("p2", "Alpha");
        _gateway.Vitals["p2"] = SickVitals(Now.AddHours(-1));

        var page = await _sut.SearchPatientsAsync(null, 20, null);

        _gateway.SearchCalls.Should().Be(1);
        _gateway.RecentVitalsCalls.Should().Be(1);
        _gateway.LastRecentVitalsIds.Should().BeEquivalentTo(["p1", "p2"]);
        page.Items.Select(item => item.Patient.Family).Should().Equal("Alpha", "Zeta");
        page.Items[0].Risk!.Band.Should().Be("High");
        page.Items[0].Risk!.IsStale.Should().BeFalse();
        page.Items[1].Risk.Should().BeNull(); // no vitals → no score
    }

    [Fact]
    public async Task Search_SecondCall_ServesVitalsFromCache()
    {
        _gateway.Add("p1", "Khan");

        await _sut.SearchPatientsAsync(null, 20, null);
        await _sut.SearchPatientsAsync(null, 20, null);

        _gateway.RecentVitalsCalls.Should().Be(1);
    }

    [Fact]
    public async Task Search_VitalsOlderThan24h_AreFlaggedStale()
    {
        _gateway.Add("p1", "Khan");
        _gateway.Vitals["p1"] = SickVitals(Now.AddHours(-25));

        var page = await _sut.SearchPatientsAsync(null, 20, null);

        page.Items[0].Risk!.IsStale.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    public Task Search_PageSizeOutOfRange_IsRejected(int count) =>
        ExpectFieldError(() => _sut.SearchPatientsAsync(null, count, null), "count");

    // ── Summary ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Summary_UsesOneGatewayCall_AndIsCached()
    {
        _gateway.Add("p1", "Khan");
        _gateway.Vitals["p1"] = SickVitals(Now.AddHours(-1));

        var first = await _sut.GetSummaryAsync("p1");
        await _sut.GetSummaryAsync("p1");

        _gateway.SummaryCalls.Should().Be(1);
        first.News2!.Total.Should().Be(11);
        first.Vitals.Systolic.Latest!.Value.Should().Be(96);
        first.Vitals.HeartRate.Series.Should().HaveCount(2);
    }

    [Fact]
    public async Task Update_InvalidatesCachedSummary()
    {
        _gateway.Add("p1", "Khan", version: "1");
        await _sut.GetSummaryAsync("p1");

        await _sut.UpdatePatientAsync("p1", Valid(), "1");
        var after = await _sut.GetSummaryAsync("p1");

        _gateway.SummaryCalls.Should().Be(2);
        after.Demographics.Version.Should().Be("2");
    }

    [Fact]
    public async Task Handoff_ContainsSbarSectionsAndScore()
    {
        _gateway.Add("p1", "Khan");
        _gateway.Vitals["p1"] = SickVitals(Now.AddHours(-1));

        var text = await _sut.GetHandoffTextAsync("p1");

        text.Should().Contain("S — Situation").And.Contain("B — Background").And.Contain("A — Assessment").And.Contain("R — Recommendation");
        text.Should().Contain("NEWS2 11 (high)");
        text.Length.Should().BeLessThanOrEqualTo(ChallengeHandoffFormatter.MaxLength);
    }

    // NEWS2 11 (High): RR 26, SpO₂ 91, SBP 96, HR 118, Temp 38.6 — plus an older normal HR
    private static List<VitalReading> SickVitals(DateTimeOffset at) =>
    [
        new(VitalKind.RespiratoryRate, 26, "/min", at),
        new(VitalKind.SpO2, 91, "%", at),
        new(VitalKind.SystolicBp, 96, "mmHg", at),
        new(VitalKind.DiastolicBp, 60, "mmHg", at),
        new(VitalKind.HeartRate, 80, "/min", at.AddHours(-6)),
        new(VitalKind.HeartRate, 118, "/min", at),
        new(VitalKind.Temperature, 38.6m, "°C", at),
    ];
}
