using System.Globalization;

namespace NitroController.Core.Services;

public enum CliCommandKind
{
    None,
    Help,
    Status,
    SetMode,
    SetFan,
    SetRgb,
    SetBrightness,
    SetBatteryLimit,
    SetSafeMode,
    Exit,
    Invalid
}

public sealed record CliCommand(CliCommandKind Kind, string? Value = null, string? Error = null);

public static class CliCommandParser
{
    public static bool TryParse(string[]? args, out CliCommand command)
    {
        bool found = TryParseAll(args, out IReadOnlyList<CliCommand> commands);
        command = found ? commands[0] : new CliCommand(CliCommandKind.None, null, null);
        return found;
    }

    /// <summary>Parses every CLI command in <paramref name="args"/>, in order, so options can be combined.</summary>
    public static bool TryParseAll(string[]? args, out IReadOnlyList<CliCommand> commands)
    {
        List<CliCommand> parsed = [];
        commands = parsed;

        if (args is null || args.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < args.Length; i++)
        {
            string raw = args[i]?.Trim() ?? string.Empty;
            if (raw.Length == 0)
            {
                continue;
            }

            if (raw.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                raw.Equals("/?", StringComparison.OrdinalIgnoreCase))
            {
                parsed.Add(new CliCommand(CliCommandKind.Help, null, null));
                continue;
            }

            if (raw.Equals("--status", StringComparison.OrdinalIgnoreCase))
            {
                parsed.Add(new CliCommand(CliCommandKind.Status, null, null));
                continue;
            }

            if (raw.Equals("--exit", StringComparison.OrdinalIgnoreCase))
            {
                parsed.Add(new CliCommand(CliCommandKind.Exit, null, null));
                continue;
            }

            if (TryMatchOption(raw, "--safe-mode", args, ref i, out string? safeModeValue))
            {
                parsed.Add(ParseSafeMode(safeModeValue));
                continue;
            }

            if (TryMatchOption(raw, "--mode", args, ref i, out string? modeValue))
            {
                parsed.Add(ParseMode(modeValue));
                continue;
            }

            if (TryMatchOption(raw, "--fan", args, ref i, out string? fanValue))
            {
                parsed.Add(ParseFan(fanValue));
                continue;
            }

            if (TryMatchOption(raw, "--rgb", args, ref i, out string? rgbValue))
            {
                parsed.Add(ParseRgb(rgbValue));
                continue;
            }

            if (TryMatchOption(raw, "--brightness", args, ref i, out string? brightnessValue))
            {
                parsed.Add(ParseBrightness(brightnessValue));
                continue;
            }

            if (TryMatchOption(raw, "--battery-limit", args, ref i, out string? batteryLimitValue))
            {
                parsed.Add(ParseBatteryLimit(batteryLimitValue));
            }
        }

        // "--json" belongs to --status, wherever it stands on the line.
        if (args.Any(a => "--json".Equals(a?.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            for (int i = 0; i < parsed.Count; i++)
                if (parsed[i].Kind == CliCommandKind.Status) parsed[i] = parsed[i] with { Value = JsonFormat };
        }

        return parsed.Count > 0;
    }

    /// <summary>Value of a <see cref="CliCommandKind.Status"/> command that asks for JSON.</summary>
    public const string JsonFormat = "json";

    public static string GetHelpText()
    {
        return """
               Nitro-Controller CLI Usage:
                 NitroController.exe --mode <silent|quiet|balanced|performance|turbo|eco>
                 NitroController.exe --fan <auto|max|custom>
                 NitroController.exe --rgb <on|off>
                 NitroController.exe --brightness <0..100>
                 NitroController.exe --battery-limit <80|100>
                 NitroController.exe --safe-mode <on|off>
                 NitroController.exe --status [--json]
                 NitroController.exe --exit
                 NitroController.exe --help | -h | /?

               Options can be combined. --mode, --fan auto|max and --battery-limit also work
               when the app is not running; the others need a running instance.
               """;
    }

    public static string Serialize(CliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command.Kind switch
        {
            CliCommandKind.None => "NONE",
            CliCommandKind.Help => "HELP",
            CliCommandKind.Status => command.Value == JsonFormat ? "STATUS:json" : "STATUS",
            CliCommandKind.SetMode => $"SET_MODE:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetFan => $"SET_FAN:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetRgb => $"SET_RGB:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetBrightness => $"SET_BRIGHTNESS:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetBatteryLimit => $"SET_BATTERY_LIMIT:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetSafeMode => $"SET_SAFE_MODE:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.Exit => "EXIT",
            CliCommandKind.Invalid => $"INVALID:{SanitizeSingleLine(command.Error)}",
            _ => "INVALID:Unsupported command kind"
        };
    }

    public static CliCommand Deserialize(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Empty IPC command.");
        }

        string trimmed = payload.Trim();
        int separator = trimmed.IndexOf(':');
        string verb = separator >= 0 ? trimmed[..separator].Trim() : trimmed;
        string? value = separator >= 0 ? trimmed[(separator + 1)..].Trim() : null;

        if (verb.Equals("NONE", StringComparison.OrdinalIgnoreCase))
        {
            return new CliCommand(CliCommandKind.None, null, null);
        }

        if (verb.Equals("HELP", StringComparison.OrdinalIgnoreCase))
        {
            return new CliCommand(CliCommandKind.Help, null, null);
        }

        if (verb.Equals("STATUS", StringComparison.OrdinalIgnoreCase))
        {
            return new CliCommand(CliCommandKind.Status, JsonFormat.Equals(value, StringComparison.OrdinalIgnoreCase) ? JsonFormat : null, null);
        }

        if (verb.Equals("SET_MODE", StringComparison.OrdinalIgnoreCase))
        {
            return ParseMode(value);
        }

        if (verb.Equals("SET_FAN", StringComparison.OrdinalIgnoreCase))
        {
            return ParseFan(value);
        }

        if (verb.Equals("SET_RGB", StringComparison.OrdinalIgnoreCase))
        {
            return ParseRgb(value);
        }

        if (verb.Equals("SET_BRIGHTNESS", StringComparison.OrdinalIgnoreCase))
        {
            return ParseBrightness(value);
        }

        if (verb.Equals("SET_BATTERY_LIMIT", StringComparison.OrdinalIgnoreCase))
        {
            return ParseBatteryLimit(value);
        }

        if (verb.Equals("SET_SAFE_MODE", StringComparison.OrdinalIgnoreCase))
        {
            return ParseSafeMode(value);
        }

        if (verb.Equals("EXIT", StringComparison.OrdinalIgnoreCase))
        {
            return new CliCommand(CliCommandKind.Exit, null, null);
        }

        if (verb.Equals("INVALID", StringComparison.OrdinalIgnoreCase))
        {
            return new CliCommand(CliCommandKind.Invalid, null, string.IsNullOrWhiteSpace(value) ? "Invalid command." : value);
        }

        return new CliCommand(CliCommandKind.Invalid, null, $"Unknown IPC command: '{verb}'.");
    }

    private static bool TryMatchOption(string currentArg, string flagName, string[] args, ref int index, out string? value)
    {
        if (currentArg.Equals(flagName, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 < args.Length)
            {
                string next = args[index + 1]?.Trim() ?? string.Empty;
                if (!next.StartsWith("-", StringComparison.Ordinal) || int.TryParse(next, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    index++;
                    value = next;
                    return true;
                }
            }

            value = null;
            return true;
        }

        string prefix = flagName + "=";
        if (currentArg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = currentArg[prefix.Length..].Trim();
            return true;
        }

        value = null;
        return false;
    }

    private static CliCommand ParseMode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Missing value for --mode. Expected: silent, quiet, balanced, performance, turbo, or eco.");
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "silent" or "quiet" => new CliCommand(CliCommandKind.SetMode, "Silent", null),
            "balanced" => new CliCommand(CliCommandKind.SetMode, "Balanced", null),
            "performance" => new CliCommand(CliCommandKind.SetMode, "Performance", null),
            "turbo" => new CliCommand(CliCommandKind.SetMode, "Turbo", null),
            "eco" => new CliCommand(CliCommandKind.SetMode, "Eco", null),
            _ => new CliCommand(CliCommandKind.Invalid, null, $"Invalid mode '{value}'. Expected: silent, quiet, balanced, performance, turbo, or eco.")
        };
    }

    private static CliCommand ParseFan(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Missing value for --fan. Expected: auto, max, or custom.");
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "auto" => new CliCommand(CliCommandKind.SetFan, "Auto", null),
            "max" => new CliCommand(CliCommandKind.SetFan, "Max", null),
            "custom" => new CliCommand(CliCommandKind.SetFan, "Custom", null),
            _ => new CliCommand(CliCommandKind.Invalid, null, $"Invalid fan mode '{value}'. Expected: auto, max, or custom.")
        };
    }

    private static CliCommand ParseRgb(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Missing value for --rgb. Expected: on or off.");
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "on" => new CliCommand(CliCommandKind.SetRgb, "on", null),
            "off" => new CliCommand(CliCommandKind.SetRgb, "off", null),
            _ => new CliCommand(CliCommandKind.Invalid, null, $"Invalid RGB value '{value}'. Expected: on or off.")
        };
    }

    private static CliCommand ParseSafeMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "on" => new CliCommand(CliCommandKind.SetSafeMode, "on", null),
        "off" => new CliCommand(CliCommandKind.SetSafeMode, "off", null),
        null or "" => new CliCommand(CliCommandKind.Invalid, null, "Missing value for --safe-mode. Expected: on or off."),
        _ => new CliCommand(CliCommandKind.Invalid, null, $"Invalid Safe Mode value '{value}'. Expected: on or off.")
    };

    private static CliCommand ParseBrightness(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Missing value for --brightness. Expected an integer from 0 to 100.");
        }

        if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int brightness) ||
            brightness < 0 ||
            brightness > 100)
        {
            return new CliCommand(CliCommandKind.Invalid, null, $"Invalid brightness '{value}'. Expected an integer from 0 to 100.");
        }

        return new CliCommand(CliCommandKind.SetBrightness, brightness.ToString(CultureInfo.InvariantCulture), null);
    }

    private static CliCommand ParseBatteryLimit(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return new CliCommand(CliCommandKind.Invalid, null, "Missing value for --battery-limit. Expected: 80 or 100.");
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "80" or "on" or "1" or "true" => new CliCommand(CliCommandKind.SetBatteryLimit, "80", null),
            "100" or "off" or "0" or "false" => new CliCommand(CliCommandKind.SetBatteryLimit, "100", null),
            _ => new CliCommand(CliCommandKind.Invalid, null, $"Invalid battery limit '{value}'. Expected: 80 or 100.")
        };
    }

    private static string SanitizeSingleLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    }
}
