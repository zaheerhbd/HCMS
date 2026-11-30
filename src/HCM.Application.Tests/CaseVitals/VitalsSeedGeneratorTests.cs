using FluentAssertions;
using HCM.Domain.Challenge;
using HCM.Infrastructure.Persistence.Seed;
using Xunit;
using Profile = HCM.Infrastructure.Persistence.Seed.VitalsSeedGenerator.Profile;

namespace HCM.Application.Tests.CaseVitals;

public class VitalsSeedGeneratorTests
{
    private static readonly DateTimeOffset Anchor = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(Profile.Stable, News2Band.Low)]
    [InlineData(Profile.Watch, News2Band.LowMedium)]
    [InlineData(Profile.Unwell, News2Band.Medium)]
    [InlineData(Profile.Deteriorating, News2Band.High)]
    public void Generate_NewestReadingsLandInTheProfilesNews2Band(Profile profile, News2Band expectedBand)
    {
        var readings = VitalsSeedGenerator.Generate("CASE-2026-00001", profile, Anchor);

        var news2 = News2Calculator.Calculate(LatestVitals.FromReadings(readings));

        news2!.Band.Should().Be(expectedBand);
        news2.IsPartial.Should().BeFalse();
    }

    [Fact]
    public void Generate_SixReadingsOfEachVital_NewestTwoHoursBeforeAnchor()
    {
        var readings = VitalsSeedGenerator.Generate("CASE-2026-00001", Profile.Stable, Anchor);

        readings.Should().HaveCount(36);
        readings.GroupBy(r => r.Kind).Should().HaveCount(6).And.OnlyContain(group => group.Count() == 6);
        readings.Max(r => r.EffectiveAt).Should().Be(Anchor.AddHours(-2));
        readings.Should().OnlyContain(r => r.Value > 0);
        readings.Where(r => r.Kind == VitalKind.SpO2).Should().OnlyContain(r => r.Value <= 100);
    }

    [Fact]
    public void Generate_SameCaseNumber_GivesSameValues()
    {
        var first = VitalsSeedGenerator.Generate("CASE-2026-00007", Profile.Unwell, Anchor);
        var second = VitalsSeedGenerator.Generate("CASE-2026-00007", Profile.Unwell, Anchor);

        second.Should().Equal(first);
    }

    [Fact]
    public void ProfileFor_SpreadsCasesAcrossAllProfiles()
    {
        var profiles = Enumerable.Range(0, 12).Select(VitalsSeedGenerator.ProfileFor).ToList();

        profiles.Should().Contain([Profile.Stable, Profile.Watch, Profile.Unwell, Profile.Deteriorating]);
    }
}
