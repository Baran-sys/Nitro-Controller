using System;
using System.Linq;
using System.Text.RegularExpressions;
using NitroController.Helpers;

namespace NitroController.Core.Hardware;

public enum CoolBoostSupport
{
    /// <summary>The model is not known to have CoolBoost, or its firmware refused it.</summary>
    NotSupported,
    /// <summary>Acer's manual names CoolBoost for the model, but nobody has confirmed the firmware call on it.</summary>
    Unconfirmed,
    /// <summary>A confirmed model whose firmware gave no usable answer. Nothing may be written.</summary>
    Unknown,
    Supported
}

public readonly record struct CoolBoostState(CoolBoostSupport Support, bool Enabled = false);

/// <summary>
/// Acer CoolBoost, which raises the highest speed the firmware uses in Auto. It is function 7 of the APGeAction
/// WMI class, the same call NitroSense makes.
/// A readable answer does not prove support: a PHN16-71 reports "off" but refuses the change. So only models on which
/// switching and reading back were confirmed are ever written.
/// </summary>
/// <param name="send">Calls an APGeAction method; null means the call failed or timed out.</param>
/// <param name="model">SMBIOS product name.</param>
internal sealed class CoolBoostControl(Func<string, ulong, ulong?> send, string? model)
{
    internal const ulong Query = 0x0207;
    internal const ulong Selection = 0x07;
    internal const ulong EnabledBit = 1ul << 16;
    private const byte FirmwareUnsupported = 0xE1;

    private static readonly string[] ConfirmedModels = ["AN515-45", "AN515-57"];

    private static readonly string[] DocumentedModels =
    [
        "AN515-44", "AN515-55", "AN515-56",
        "AN517-41", "AN517-52", "AN517-53", "AN517-54"
    ];

    private readonly CoolBoostSupport _modelSupport = ForModel(model);
    private bool _refused;

    internal static CoolBoostSupport ForModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return CoolBoostSupport.NotSupported;
        if (ConfirmedModels.Any(Matches)) return CoolBoostSupport.Supported;
        return DocumentedModels.Any(Matches) ? CoolBoostSupport.Unconfirmed : CoolBoostSupport.NotSupported;

        bool Matches(string code) => Regex.IsMatch(model, $"(?<![A-Za-z0-9]){Regex.Escape(code)}(?![0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public CoolBoostState Read()
    {
        if (_refused) return new(CoolBoostSupport.NotSupported);
        // Other models are not even asked, because the answer would change nothing.
        return _modelSupport == CoolBoostSupport.Supported
            ? Decode(send(AcerWmi.ApgeMethods.GetFunction, Query))
            : new(_modelSupport);
    }

    /// <summary>Writes only a real change and returns the state read back afterwards.</summary>
    public CoolBoostState Set(bool enabled)
    {
        var current = Read();
        if (current.Support != CoolBoostSupport.Supported || current.Enabled == enabled) return current;

        ulong? answer = send(AcerWmi.ApgeMethods.SetFunction, Selection | (enabled ? EnabledBit : 0));
        if (answer is null) return new(CoolBoostSupport.Unknown);
        if ((answer.Value & 0xFF) != 0)
        {
            _refused = true;
            return new(CoolBoostSupport.NotSupported);
        }
        return Read();
    }

    internal static CoolBoostState Decode(ulong? answer)
    {
        if (answer is not ulong raw) return new(CoolBoostSupport.Unknown);
        // Byte 0 is the firmware's status, byte 1 the state.
        ulong state = (raw >> 8) & 0xFF;
        return (raw & 0xFF) switch
        {
            0 when state <= 1 => new(CoolBoostSupport.Supported, state == 1),
            FirmwareUnsupported => new(CoolBoostSupport.NotSupported),
            _ => new(CoolBoostSupport.Unknown)
        };
    }
}
