namespace NitroController.Mode;

/// <summary>
/// Identifies which rule or safety policy determined the active fan target on a control tick.
/// </summary>
public enum FanOverrideReason
{
    /// <summary>Normal user fan curve.</summary>
    Curve,

    /// <summary>Smart Boost / Anti-Throttle RPM floor raised the fan above the curve.</summary>
    AntiThrottle,

    /// <summary>Hard thermal override threshold (CPU/GPU) bypassed dwell/smoothing.</summary>
    HardOverride,

    /// <summary>GPU fan was raised to assist a hot CPU sharing the same heatsink while dGPU sleeps.</summary>
    SharedHeatsink,

    /// <summary>Sustained or critical thermal emergency forced 100% cooling.</summary>
    Emergency,

    /// <summary>Consecutive invalid sensor reads triggered hardware Auto failsafe.</summary>
    SensorFailsafe,

    /// <summary>External EC contention / stale sensor latency held fans at the highest recent safe temperature.</summary>
    EcStaleSafe,

    /// <summary>The curve asks for 0 RPM, but the laptop is too warm to stop the fans, so they turn slowly.</summary>
    WarmIdle,

    /// <summary>The laptop's own fan control decides.</summary>
    Auto,

    /// <summary>The fans run at full speed, as chosen.</summary>
    Max
}
