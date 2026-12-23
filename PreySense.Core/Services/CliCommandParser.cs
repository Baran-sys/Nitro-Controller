using System.Globalization;

namespace PreySense.Core.Services;

public enum CliCommandKind
{
    None,
    Help,
    Status,
    SetMode,
    SetFan,
    SetRgb,
    SetBrightness,
    Invalid
}

public sealed record CliCommand(CliCommandKind Kind, string? Value = null, string? Error = null);

public static class CliCommandParser
{
    public static bool TryParse(string[]? args, out CliCommand command)
    {
        command = new CliCommand(CliCommandKind.None, null, null);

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
                command = new CliCommand(CliCommandKind.Help, null, null);
                return true;
            }

            if (raw.Equals("--status", StringComparison.OrdinalIgnoreCase))
            {
                command = new CliCommand(CliCommandKind.Status, null, null);
                return true;
            }

            if (TryMatchOption(raw, "--mode", args, ref i, out string? modeValue))
            {
                command = ParseMode(modeValue);
                return true;
            }

            if (TryMatchOption(raw, "--fan", args, ref i, out string? fanValue))
            {
                command = ParseFan(fanValue);
                return true;
            }

            if (TryMatchOption(raw, "--rgb", args, ref i, out string? rgbValue))
            {
                command = ParseRgb(rgbValue);
                return true;
            }

            if (TryMatchOption(raw, "--brightness", args, ref i, out string? brightnessValue))
            {
                command = ParseBrightness(brightnessValue);
                return true;
            }
        }

        return false;
    }

    public static string GetHelpText()
    {
        return """
               PreySense CLI Usage:
                 PreySense.exe --mode <silent|quiet|balanced|performance|turbo|eco>
                 PreySense.exe --fan <auto|max|custom>
                 PreySense.exe --rgb <on|off>
                 PreySense.exe --brightness <0..100>
                 PreySense.exe --status
                 PreySense.exe --help | -h | /?
               """;
    }

    public static string Serialize(CliCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command.Kind switch
        {
            CliCommandKind.None => "NONE",
            CliCommandKind.Help => "HELP",
            CliCommandKind.Status => "STATUS",
            CliCommandKind.SetMode => $"SET_MODE:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetFan => $"SET_FAN:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetRgb => $"SET_RGB:{SanitizeSingleLine(command.Value)}",
            CliCommandKind.SetBrightness => $"SET_BRIGHTNESS:{SanitizeSingleLine(command.Value)}",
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
            return new CliCommand(CliCommandKind.Status, null, null);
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

    private static string SanitizeSingleLine(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    }
}
