using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
public sealed class FanCurvePresetTests
{
    private static readonly FanCurvePreset[] All = Enum.GetValues<FanCurvePreset>();

    private static FanCurveProfile With(FanCurvePreset preset)
    {
        var profile = FanCurveProfile.CreateDefault(1);
        FanCurvePresets.Apply(profile, preset, null);
        return profile;
    }

    private static int SpeedAt(List<FanCurvePoint> points, int temp) =>
        points.LastOrDefault(p => p.TempC <= temp)?.Rpm ?? 0;

    [TestMethod]
    public void Curves_RiseSteadilyToFullSpeedBeforeTheSafetyOverride()
    {
        foreach (var preset in All)
            foreach (bool gpu in new[] { false, true })
            {
                var points = FanCurvePresets.Points(preset, gpu, 1800, null);
                for (int i = 1; i < points.Count; i++)
                {
                    Assert.IsGreaterThan(points[i - 1].TempC, points[i].TempC);
                    Assert.IsGreaterThanOrEqualTo(points[i - 1].Rpm, points[i].Rpm);
                }
                Assert.AreEqual(FanCurveProfile.GetMaxRpm(gpu), points[^1].Rpm);
                Assert.IsLessThan(gpu ? 86 : 93, points[^1].TempC, "Default safety override temperatures are 93 and 86.");
                Assert.IsTrue(points.All(p => p.Rpm == 0 || p.Rpm >= 1800), "A running fan must stay above its slowest stable speed.");
            }
    }

    [TestMethod]
    public void CoolIsNeverSlowerThanBalanced_NorBalancedThanQuiet()
    {
        foreach (bool gpu in new[] { false, true })
            for (int temp = 30; temp <= 100; temp++)
            {
                int quiet = SpeedAt(FanCurvePresets.Points(FanCurvePreset.Quiet, gpu, 1800, null), temp);
                int balanced = SpeedAt(FanCurvePresets.Points(FanCurvePreset.Balanced, gpu, 1800, null), temp);
                int cool = SpeedAt(FanCurvePresets.Points(FanCurvePreset.Cool, gpu, 1800, null), temp);
                Assert.IsTrue(quiet <= balanced && balanced <= cool, $"{temp} °C, GPU {gpu}: {quiet} / {balanced} / {cool}");
            }
    }

    [TestMethod]
    public void EvenQuiet_CoolsAtLeastAsMuchAsTheFactoryQuietCurveWhenHot()
    {
        var factory = FanCurveProfile.CreateDefault(0);
        for (int temp = 80; temp <= 95; temp++)
        {
            Assert.IsGreaterThanOrEqualTo(Math.Min(SpeedAt(factory.CpuPoints, temp), 2850),
                SpeedAt(FanCurvePresets.Points(FanCurvePreset.Quiet, false, 1800, null), temp), $"{temp} °C");
        }
    }

    [TestMethod]
    public void Apply_KeepsChoicesThatDependOnTheLaptop_AndIsRecognised()
    {
        foreach (var preset in All)
        {
            var profile = FanCurveProfile.CreateDefault(1);
            profile.UseDirectEcFanControl = profile.AllowZeroRpmSilentIdle = profile.UseMaxCpuGpuSensor = true;
            FanCurvePresets.Apply(profile, preset, null);

            Assert.AreEqual(FanControlMode.Custom, profile.ControlMode);
            Assert.IsTrue(profile.UseDirectEcFanControl && profile.AllowZeroRpmSilentIdle && profile.UseMaxCpuGpuSensor);
            profile.Normalize(1);
            Assert.AreEqual(preset, FanCurvePresets.Find(profile, null));

            profile.CpuPoints[2].Rpm += 100;
            Assert.IsNull(FanCurvePresets.Find(profile, null));
        }
    }

    [TestMethod]
    public void SavedPreset_IsRecognisedAfterLoading()
    {
        var before = FanCurveStorage.Load(1);
        try
        {
            FanCurveStorage.Save(1, With(FanCurvePreset.Cool));
            Assert.AreEqual(FanCurvePreset.Cool, FanCurvePresets.Find(FanCurveStorage.Load(1), null));
        }
        finally { FanCurveStorage.Save(1, before); }
    }
}
