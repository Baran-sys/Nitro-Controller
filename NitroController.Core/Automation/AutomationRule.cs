using System.Text.Json.Serialization;

namespace NitroController.Core.Automation;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationTriggerType
{
    AcConnected,
    BatteryPower,
    ExternalMonitorConnected,
    TimeWindow,
    ProcessRunning
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AutomationActionType
{
    SetPowerMode,
    SetRefreshRate,
    SetRgbEnabled,
    SetRgbBrightness,
    SetFanMode,
    SleepDgpu
}

public sealed class AutomationRule
{
    public AutomationRule()
    {
    }

    public string Id { get; set; } = Guid.NewGuid().ToString();

    public string Name { get; set; } = string.Empty;

    public bool Enabled { get; set; } = true;

    public AutomationTriggerType Trigger { get; set; }

    public string? TriggerParameter { get; set; }

    public AutomationActionType Action { get; set; }

    public string ActionParameter { get; set; } = string.Empty;

    public int Priority { get; set; } = 0;
}

public sealed record AutomationContext(
    bool IsOnAcPower,
    bool HasExternalMonitor,
    TimeOnly LocalTime,
    IReadOnlyCollection<string> RunningProcesses);
