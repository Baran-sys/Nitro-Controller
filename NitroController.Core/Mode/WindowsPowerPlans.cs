using System.Runtime.InteropServices;
using System.Text;

namespace NitroController.Mode;

/// <param name="HasPowerMode">Windows offers its power mode only on plans based on Balanced.</param>
public sealed record WindowsPowerPlan(Guid Id, string Name, bool HasPowerMode);

/// <summary>The power plans installed in Windows, including the ones the user added.</summary>
public static class WindowsPowerPlans
{
    private const uint AccessScheme = 16;
    private const uint BalancedPersonality = 2;
    private static readonly Guid NoSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid Personality = new("245d8541-3943-4422-b025-13a784f679b7");

    /// <summary>Set by the tests, which must not change the power settings of the computer they run on.</summary>
    internal static bool WritesBlocked { get; set; }

    internal static Func<IReadOnlyList<WindowsPowerPlan>>? ListReader { get; set; }
    internal static Func<Guid?>? ActiveReader { get; set; }
    internal static Func<Guid, bool>? Activator { get; set; }

    public static IReadOnlyList<WindowsPowerPlan> List()
    {
        if (ListReader is not null) return ListReader();
        var plans = new List<WindowsPowerPlan>();
        try
        {
            uint size = 16;
            for (uint i = 0; PowerEnumerate(0, 0, 0, AccessScheme, i, out Guid id, ref size) == 0; i++, size = 16)
                plans.Add(new(id, ReadName(id), PowerReadACValueIndex(0, in id, in NoSubgroup, in Personality, out uint kind) != 0 || kind == BalancedPersonality));
        }
        catch (Exception ex) { AppLogger.Log($"Windows power plans could not be read: {ex.Message}"); }
        return plans;
    }

    public static Guid? Active()
    {
        if (ActiveReader is not null) return ActiveReader();
        if (PowerGetActiveScheme(0, out nint pointer) != 0) return null;
        try { return Marshal.PtrToStructure<Guid>(pointer); }
        finally { LocalFree(pointer); }
    }

    /// <summary>Switches Windows to the plan. False when it no longer exists; the active plan then stays.</summary>
    public static bool Activate(Guid plan)
    {
        if (Activator is not null) return Activator(plan);
        return WritesBlocked || Active() == plan || PowerSetActiveScheme(0, in plan) == 0;
    }

    private static string ReadName(Guid id)
    {
        uint size = 0;
        _ = PowerReadFriendlyName(0, in id, 0, 0, null, ref size);
        if (size is < 2 or > 4096) return id.ToString();
        var buffer = new byte[size];
        if (PowerReadFriendlyName(0, in id, 0, 0, buffer, ref size) != 0) return id.ToString();
        string name = Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim();
        return name.Length > 0 ? name : id.ToString();
    }

    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(nint root, nint scheme, nint subgroup, uint access, uint index, out Guid id, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(nint root, in Guid scheme, nint subgroup, nint setting, byte[]? buffer, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(nint root, in Guid scheme, in Guid subgroup, in Guid setting, out uint value);
    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(nint root, out nint scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(nint root, in Guid scheme);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint pointer);
}
