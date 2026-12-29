namespace NitroController.Mode;

/// <summary>Limits the CPU frequency on battery and charger. Hybrid CPUs have a second pair of values for P-cores.</summary>
public sealed class CpuFrequencyCap(IPowerPlanValues plan, string backupPath)
{
    public const int MinMhz = 1000;
    public const int MaxMhz = 6000;
    private static readonly Guid Maximum = new("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
    private static readonly Guid MaximumPerformanceCores = new("75b0ae3f-bce0-45a7-8c89-c9611c25e101");
    private readonly PowerPlanOverride _override = new(plan, backupPath, "CpuFrequency");

    public static CpuFrequencyCap ForWindows(string backupPath) => new(new WindowsProcessorPlan(
        (Maximum, false), (Maximum, true), (MaximumPerformanceCores, false), (MaximumPerformanceCores, true)), backupPath);

    /// <summary>Null, 0 and values that make no sense all mean no limit.</summary>
    public static int? Normalize(int? mhz) => mhz is >= MinMhz and <= MaxMhz ? mhz : null;

    // 0 is no limit in Windows; a lower limit that was already set stays.
    public bool Apply(int? mhz) => _override.Apply(Normalize(mhz) is int cap
        ? before => [.. before.Select(value => value == 0 ? (uint)cap : Math.Min(value, (uint)cap))]
        : null);
}

public enum BatteryCorePolicy { Windows, PreferEfficiency, OnlyEfficiency }

/// <summary>Which cores Windows uses on battery. Only for CPUs with P- and E-cores; the charger values are never touched.</summary>
public sealed class BatteryCorePreference(IPowerPlanValues plan, string backupPath)
{
    private static readonly Guid Threads = new("93b8b6dc-0698-4d1c-9ee4-0644e900c85d");
    private static readonly Guid ShortThreads = new("bae08b81-2d5e-4688-ad6a-13243356654b");
    private readonly PowerPlanOverride _override = new(plan, backupPath, "BatteryCores");

    public static BatteryCorePreference ForWindows(string backupPath) =>
        new(new WindowsProcessorPlan((Threads, true), (ShortThreads, true)), backupPath);

    public static BatteryCorePolicy Parse(string? value) =>
        Enum.TryParse(value, ignoreCase: true, out BatteryCorePolicy policy) && Enum.IsDefined(policy) ? policy : BatteryCorePolicy.Windows;

    public bool Apply(BatteryCorePolicy policy) => _override.Apply(policy switch
    {
        BatteryCorePolicy.PreferEfficiency => _ => [4, 4],
        BatteryCorePolicy.OnlyEfficiency => _ => [3, 3],
        _ => null
    });
}
