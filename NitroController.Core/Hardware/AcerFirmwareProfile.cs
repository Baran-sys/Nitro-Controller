using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NitroController.Core.Hardware;

public enum FirmwareFanControlStyle
{
    Auto = 0,
    FixedDuty = 1,
    BoostOverAuto = 2
}

/// <summary>
/// Per-model BIOS/EC firmware behavior profile so Nitro-Controller distinguishes
/// Boost-over-Auto EC models from Fixed-PWM-Duty EC models and applies
/// safe write ordering and minimum duty floors.
/// </summary>
public sealed record AcerFirmwareProfile
{
    public string? ModelCode { get; init; }
    public string? Board { get; init; }
    public bool FixedFanSpeeds { get; init; }
    public int MinimumFixedFanSpeed { get; init; }
    public bool RequiresBalancedModeReset { get; init; }
    public bool FanBoostReadbackReliable { get; init; } = true;
    public bool? WmiOperatingModesSupported { get; init; }
    public bool IsDynamicallyDetected { get; init; }
    public string? Family { get; init; }
    public int ModeChangeSettleMs { get; init; }
    public bool SupportsTurboMode { get; init; } = true;
    public bool SupportsEcoMode { get; init; } = true;
    public bool SupportsCustomFanControl { get; init; } = true;
    public string? Notes { get; init; }
    public bool IsExternalOverride { get; init; }

    private static readonly Regex DynamicAcerModelRegex = new(
        @"(?<![A-Za-z0-9])((?:ANV\d+S?|AN\d+|PHN?\d+S?|NL\d+)-[A-Z0-9]{2,4})(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly string[] KnownModels =
    [
        "ANV15-41", "ANV15-51", "ANV15-52",
        "ANV16-41", "ANV16-51", "ANV16-71", "ANV16-72", "ANV16-I31",
        "ANV16-42", "ANV16-61", "ANV16-A31", "ANV16-A71",
        "ANV16S-41", "ANV16S-61", "ANV16S-71",
        "AN515-44", "AN515-45", "AN515-46",
        "AN515-54", "AN515-55", "AN515-56", "AN515-57", "AN515-58",
        "AN517-41", "AN517-42", "AN517-52", "AN517-54", "AN517-55",
        "AN16-41", "AN16-42", "AN16-51", "AN16-71",
        "AN17-41", "AN17-42", "AN17-51", "AN17-71",
        "PH315-53", "PH315-54", "PH315-55",
        "PH317-55", "PH317-56",
        "PH16-71", "PH16-72", "PH18-71", "PH18-72",
        "PHN16-71", "PHN16-72", "PHN16-73", "PHN16S-71",
        "NL16-71G", "PH717-71"
    ];

    public static AcerFirmwareProfile Generic { get; } = new();

    public static AcerFirmwareProfile For(string? model, string? biosVersion = null, bool ecHidPresent = false)
    {
        _ = biosVersion;
        if (string.IsNullOrWhiteSpace(model))
            return Generic;

        if (ExternalDeviceCatalog.TryResolve(model, out var external) && external is not null)
            return external;

        string? code = KnownModels
            .OrderByDescending(c => c.Length)
            .FirstOrDefault(c =>
                Regex.IsMatch(model, $"(?<![A-Za-z0-9]){Regex.Escape(c)}(?![0-9])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));

        if (code is null)
        {
            var match = DynamicAcerModelRegex.Match(model);
            if (!match.Success)
                return Generic;

            string dynamicCode = match.Groups[1].Value.ToUpperInvariant();
            return new AcerFirmwareProfile
            {
                ModelCode = dynamicCode,
                IsDynamicallyDetected = true,
                // Leave WmiOperatingModesSupported null so WmiController live-probes
                // EC HID -> WMI 0x000A -> WMI 0x0B -> Windows fallback automatically.
                WmiOperatingModesSupported = null
            };
        }

        bool predator = code.Equals("PHN16-73", StringComparison.OrdinalIgnoreCase);
        bool phn16s = code.Equals("PHN16S-71", StringComparison.OrdinalIgnoreCase);
        bool lite = code.Equals("NL16-71G", StringComparison.OrdinalIgnoreCase);
        bool helios700 = code.Equals("PH717-71", StringComparison.OrdinalIgnoreCase);
        bool zyp = code.Equals("ANV15-51", StringComparison.OrdinalIgnoreCase) && !ecHidPresent;
        bool zyq = code.Equals("ANV15-51", StringComparison.OrdinalIgnoreCase) && ecHidPresent;
        bool noWmiModes = lite || helios700 || code is "ANV16-72" or "ANV16-I31";

        return new AcerFirmwareProfile
        {
            ModelCode = code,
            Board = zyp ? "ZYP" : zyq ? "ZYQ" : null,
            FixedFanSpeeds = helios700 || zyp || phn16s,
            MinimumFixedFanSpeed = zyp ? 30 : 0,
            RequiresBalancedModeReset = predator,
            FanBoostReadbackReliable = !code.Equals("ANV16S-61", StringComparison.OrdinalIgnoreCase),
            WmiOperatingModesSupported = predator ? null : !noWmiModes && !zyq
        };
    }

    public static FirmwareFanControlStyle ParseOverride(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return FirmwareFanControlStyle.Auto;

        if (value.Trim().Equals("FixedDuty", StringComparison.OrdinalIgnoreCase))
            return FirmwareFanControlStyle.FixedDuty;

        if (value.Trim().Equals("BoostOverAuto", StringComparison.OrdinalIgnoreCase))
            return FirmwareFanControlStyle.BoostOverAuto;

        return FirmwareFanControlStyle.Auto;
    }

    public bool ResolveFixedFanSpeeds(string? overrideValue) => ParseOverride(overrideValue) switch
    {
        FirmwareFanControlStyle.FixedDuty => true,
        FirmwareFanControlStyle.BoostOverAuto => false,
        _ => FixedFanSpeeds
    };
}
