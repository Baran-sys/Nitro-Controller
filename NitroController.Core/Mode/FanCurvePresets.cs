using System;
using System.Collections.Generic;
using System.Linq;

namespace NitroController.Mode;

public enum FanCurvePreset { Quiet, Balanced, Cool }

/// <summary>
/// Ready-made fan curves. Speeds are shares of the fan's own top speed, so they fit every model, and each
/// curve reaches full speed before the temperature at which the safety override would step in.
/// </summary>
public static class FanCurvePresets
{
    private static (int TempC, int Percent)[] CpuCurve(FanCurvePreset preset) => preset switch
    {
        FanCurvePreset.Quiet => [(55, 0), (62, 28), (72, 38), (80, 50), (87, 72), (92, 100)],
        FanCurvePreset.Balanced => [(48, 0), (55, 30), (65, 42), (75, 58), (83, 78), (90, 100)],
        FanCurvePreset.Cool => [(40, 32), (50, 42), (60, 55), (70, 72), (78, 88), (85, 100)],
        _ => throw new ArgumentOutOfRangeException(nameof(preset))
    };

    // The GPU is allowed less heat than the CPU, so its curves start earlier.
    private static (int TempC, int Percent)[] GpuCurve(FanCurvePreset preset) => preset switch
    {
        FanCurvePreset.Quiet => [(50, 0), (57, 28), (66, 38), (74, 50), (80, 72), (85, 100)],
        FanCurvePreset.Balanced => [(45, 0), (52, 30), (61, 42), (69, 58), (76, 78), (83, 100)],
        FanCurvePreset.Cool => [(38, 32), (46, 42), (55, 55), (63, 72), (70, 88), (77, 100)],
        _ => throw new ArgumentOutOfRangeException(nameof(preset))
    };

    public static List<FanCurvePoint> Points(FanCurvePreset preset, bool gpu, int minRpm, FanCalibrationData? calibration)
    {
        int max = FanCurveProfile.GetMaxRpm(gpu, calibration);
        return (gpu ? GpuCurve(preset) : CpuCurve(preset))
            .Select(p => new FanCurvePoint(p.TempC, p.Percent switch
            {
                0 => 0,
                100 => max,
                _ => Math.Clamp((int)Math.Round(max * p.Percent / 100.0 / 50) * 50, Math.Min(minRpm, max), max)
            }))
            .ToList();
    }

    /// <summary>
    /// Puts the preset's curve and timing into the profile. What the user chose about 0 RPM, Direct-EC, and
    /// sensors stays, because that depends on the laptop.
    /// </summary>
    public static void Apply(FanCurveProfile profile, FanCurvePreset preset, FanCalibrationData? calibration)
    {
        profile.ControlMode = FanControlMode.Custom;
        profile.CpuPoints = Points(preset, gpu: false, profile.MinRpmFloor, calibration);
        profile.GpuPoints = Points(preset, gpu: true, profile.MinRpmFloor, calibration);
        (profile.RampUpSeconds, profile.RampDownSeconds, profile.HysteresisCelsius) = preset switch
        {
            FanCurvePreset.Quiet => (4, 6, 4),
            FanCurvePreset.Balanced => (2, 4, 2),
            _ => (1, 6, 2)
        };
        profile.SyncStagesFromPoints(calibration);
    }

    /// <summary>The preset whose curve the profile currently has, or null once the user has changed it.</summary>
    public static FanCurvePreset? Find(FanCurveProfile profile, FanCalibrationData? calibration)
    {
        if (profile.ControlMode != FanControlMode.Custom) return null;
        foreach (FanCurvePreset preset in Enum.GetValues<FanCurvePreset>())
        {
            if (Same(profile.CpuPoints, Points(preset, gpu: false, profile.MinRpmFloor, calibration))
                && Same(profile.GpuPoints, Points(preset, gpu: true, profile.MinRpmFloor, calibration)))
                return preset;
        }
        return null;
    }

    private static bool Same(List<FanCurvePoint> a, List<FanCurvePoint> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.TempC == p.Second.TempC && p.First.Rpm == p.Second.Rpm);
}
