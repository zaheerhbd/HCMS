using FluentAssertions;
using HCM.Domain.Challenge;

namespace HCM.Application.Tests.Challenge;

// Table-driven tests for every NEWS2 scoring boundary (RCP NEWS2 chart, SpO₂ Scale 1).
public class News2CalculatorTests
{
    // ── Respiration rate: ≤8→3 | 9–11→1 | 12–20→0 | 21–24→2 | ≥25→3 ──
    [Theory]
    [InlineData(0, 3)] [InlineData(8, 3)]
    [InlineData(9, 1)] [InlineData(11, 1)]
    [InlineData(12, 0)] [InlineData(20, 0)]
    [InlineData(21, 2)] [InlineData(24, 2)]
    [InlineData(25, 3)] [InlineData(40, 3)]
    public void RespiratoryRate_Boundaries(int value, int expectedPoints) =>
        News2Calculator.ScoreRespiratoryRate(value).Should().Be(expectedPoints);

    // ── SpO₂ Scale 1: ≤91→3 | 92–93→2 | 94–95→1 | ≥96→0 ──
    [Theory]
    [InlineData(80, 3)] [InlineData(91, 3)]
    [InlineData(92, 2)] [InlineData(93, 2)]
    [InlineData(94, 1)] [InlineData(95, 1)]
    [InlineData(96, 0)] [InlineData(100, 0)]
    public void SpO2Scale1_Boundaries(int value, int expectedPoints) =>
        News2Calculator.ScoreSpO2Scale1(value).Should().Be(expectedPoints);

    // ── Systolic BP: ≤90→3 | 91–100→2 | 101–110→1 | 111–219→0 | ≥220→3 ──
    [Theory]
    [InlineData(70, 3)] [InlineData(90, 3)]
    [InlineData(91, 2)] [InlineData(100, 2)]
    [InlineData(101, 1)] [InlineData(110, 1)]
    [InlineData(111, 0)] [InlineData(219, 0)]
    [InlineData(220, 3)] [InlineData(250, 3)]
    public void SystolicBp_Boundaries(int value, int expectedPoints) =>
        News2Calculator.ScoreSystolicBp(value).Should().Be(expectedPoints);

    // ── Pulse: ≤40→3 | 41–50→1 | 51–90→0 | 91–110→1 | 111–130→2 | ≥131→3 ──
    [Theory]
    [InlineData(30, 3)] [InlineData(40, 3)]
    [InlineData(41, 1)] [InlineData(50, 1)]
    [InlineData(51, 0)] [InlineData(90, 0)]
    [InlineData(91, 1)] [InlineData(110, 1)]
    [InlineData(111, 2)] [InlineData(130, 2)]
    [InlineData(131, 3)] [InlineData(180, 3)]
    public void HeartRate_Boundaries(int value, int expectedPoints) =>
        News2Calculator.ScoreHeartRate(value).Should().Be(expectedPoints);

    // ── Temperature °C: ≤35.0→3 | 35.1–36.0→1 | 36.1–38.0→0 | 38.1–39.0→1 | ≥39.1→2 ──
    [Theory]
    [InlineData("34.0", 3)] [InlineData("35.0", 3)]
    [InlineData("35.1", 1)] [InlineData("36.0", 1)]
    [InlineData("36.1", 0)] [InlineData("38.0", 0)]
    [InlineData("38.1", 1)] [InlineData("39.0", 1)]
    [InlineData("39.1", 2)] [InlineData("41.0", 2)]
    public void Temperature_Boundaries(string value, int expectedPoints) =>
        News2Calculator.ScoreTemperature(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(expectedPoints);

    // ── Bands: 0–4 Low (LowMedium if any single 3) | 5–6 Medium | ≥7 High ──
    [Theory]
    [InlineData(0, false, News2Band.Low)]
    [InlineData(4, false, News2Band.Low)]
    [InlineData(3, true, News2Band.LowMedium)]
    [InlineData(4, true, News2Band.LowMedium)]
    [InlineData(5, false, News2Band.Medium)]
    [InlineData(6, true, News2Band.Medium)]
    [InlineData(7, false, News2Band.High)]
    [InlineData(20, true, News2Band.High)]
    public void Band_Boundaries(int total, bool anyThree, News2Band expected) =>
        News2Calculator.ToBand(total, anyThree).Should().Be(expected);

    [Fact]
    public void Calculate_AllParametersPresent_SumsPointsAndIsNotPartial()
    {
        // RR 26→3, SpO₂ 91→3, SBP 96→2, HR 118→2, Temp 38.6→1 = 11 → High
        var result = News2Calculator.Calculate(new LatestVitals(26, 91, 96, 118, 38.6m, DateTimeOffset.UtcNow));

        result!.Total.Should().Be(11);
        result.Band.Should().Be(News2Band.High);
        result.IsPartial.Should().BeFalse();
        result.Parameters.Should().HaveCount(5);
    }

    [Fact]
    public void Calculate_MissingSpO2_IsPartialAndListsMissing()
    {
        var result = News2Calculator.Calculate(new LatestVitals(16, null, 125, 78, 36.8m, DateTimeOffset.UtcNow));

        result!.IsPartial.Should().BeTrue();
        result.Missing.Should().Equal(News2Calculator.SpO2);
        result.Total.Should().Be(0);
    }

    [Fact]
    public void Calculate_NoParameters_ReturnsNull() =>
        News2Calculator.Calculate(new LatestVitals(null, null, null, null, null, null)).Should().BeNull();

    [Fact]
    public void Calculate_SingleRedScoreWithLowTotal_IsLowMedium()
    {
        // only SBP 88 → 3; everything else normal
        var result = News2Calculator.Calculate(new LatestVitals(18, 97, 88, 84, 36.5m, null));

        result!.Total.Should().Be(3);
        result.Band.Should().Be(News2Band.LowMedium);
    }

    [Fact]
    public void LatestVitals_FromReadings_PicksNewestPerKind()
    {
        var older = DateTimeOffset.UtcNow.AddHours(-5);
        var newer = DateTimeOffset.UtcNow.AddHours(-1);
        var latest = LatestVitals.FromReadings(
        [
            new VitalReading(VitalKind.HeartRate, 80, "/min", older),
            new VitalReading(VitalKind.HeartRate, 120, "/min", newer),
            new VitalReading(VitalKind.Temperature, 37.0m, "°C", older),
        ]);

        latest.HeartRate.Should().Be(120);
        latest.Temperature.Should().Be(37.0m);
        latest.SpO2.Should().BeNull();
        latest.MostRecentAt.Should().Be(newer);
    }
}
