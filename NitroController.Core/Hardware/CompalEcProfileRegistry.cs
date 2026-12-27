using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NitroController.Core.Hardware;

/// <summary>
/// Schema-validated loader for external JSON Compal Direct-EC profiles (%LocalAppData%\NitroController\ec-profiles.json).
/// All external profiles are strictly bounds-checked (MMIO window, LUT step count, XRAM fan addresses)
/// and ALWAYS forced to RequiresLiveQualification = true so no unverified profile can ever bypass Stage 1+2 safety checks.
/// </summary>
public static class CompalEcProfileRegistry
{
    public sealed class JsonProfileDto
    {
        public string? ProfileId { get; set; }
        public string? ModelToken { get; set; }
        public string? ExpectedBaseBoard { get; set; }
        public string? EcVersion { get; set; }
        public string? ExpectedMmioBaseHex { get; set; }
        public byte MaxDirectLevel { get; set; }
        public string? CpuFlagsXramHex { get; set; }
        public string? CpuLevelXramHex { get; set; }
        public string? GpuFlagsXramHex { get; set; }
        public string? GpuLevelXramHex { get; set; }
    }

    public static string DefaultExternalRegistryPath => NitroController.Core.Configuration.LegacyFiles.LocalAppData("ec-profiles.json");

    public static bool TryParseHexU64(string? hex, out ulong value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string cleaned = hex.Trim();
        if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[2..];
        return ulong.TryParse(cleaned, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseHexU16(string? hex, out ushort value)
    {
        value = 0;
        if (!TryParseHexU64(hex, out ulong u64) || u64 > ushort.MaxValue)
            return false;
        value = (ushort)u64;
        return true;
    }

    public static bool TryValidateDto(JsonProfileDto? dto, out CompalDirectEcProfile? profile, out string error)
    {
        profile = null;
        error = string.Empty;
        if (dto is null) { error = "Null profile entry."; return false; }
        if (string.IsNullOrWhiteSpace(dto.ProfileId) || string.IsNullOrWhiteSpace(dto.ModelToken) || string.IsNullOrWhiteSpace(dto.EcVersion))
        {
            error = "Missing required ProfileId, ModelToken, or EcVersion.";
            return false;
        }
        if (!TryParseHexU64(dto.ExpectedMmioBaseHex, out ulong mmioBase)
            || mmioBase < 0xFC000000UL || mmioBase >= 0xFF000000UL)
        {
            error = $"ExpectedMmioBaseHex '{dto.ExpectedMmioBaseHex}' is outside safe Compal EC range 0xFC000000..0xFEFFFFFF.";
            return false;
        }
        if (dto.MaxDirectLevel is < 10 or > 120)
        {
            error = $"MaxDirectLevel {dto.MaxDirectLevel} is outside valid LUT bounds [10..120].";
            return false;
        }
        if (!TryParseHexU16(dto.CpuFlagsXramHex, out ushort cf)
            || !TryParseHexU16(dto.CpuLevelXramHex, out ushort cl)
            || !TryParseHexU16(dto.GpuFlagsXramHex, out ushort gf)
            || !TryParseHexU16(dto.GpuLevelXramHex, out ushort gl))
        {
            error = "One or more XRAM hex addresses are invalid.";
            return false;
        }

        static bool IsSafeFanXram(ushort addr) => addr is >= 0xF300 and <= 0xF5FF;
        if (!IsSafeFanXram(cf) || !IsSafeFanXram(cl) || !IsSafeFanXram(gf) || !IsSafeFanXram(gl))
        {
            error = "XRAM fan register addresses must fall inside 0xF300..0xF5FF.";
            return false;
        }

        if (new HashSet<ushort> { cf, cl, gf, gl }.Count != 4)
        {
            error = "The four XRAM fan register addresses must all be different.";
            return false;
        }

        // Security invariant: external JSON profiles MUST pass live Stage 1+2 qualification.
        profile = new CompalDirectEcProfile(
            ProfileId: dto.ProfileId.Trim(),
            ModelToken: dto.ModelToken.Trim(),
            ExpectedBaseBoard: string.IsNullOrWhiteSpace(dto.ExpectedBaseBoard) ? null : dto.ExpectedBaseBoard.Trim(),
            EcVersion: dto.EcVersion.Trim(),
            ExpectedMmioBase: mmioBase,
            MaxDirectLevel: dto.MaxDirectLevel,
            CpuFlagsXram: cf,
            CpuLevelXram: cl,
            GpuFlagsXram: gf,
            GpuLevelXram: gl,
            RequiresLiveQualification: true);
        return true;
    }

    public static IReadOnlyList<CompalDirectEcProfile> LoadExternalJson(string json, List<string>? rejectedReasons = null)
    {
        var result = new List<CompalDirectEcProfile>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            var dtos = JsonSerializer.Deserialize<List<JsonProfileDto>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
            if (dtos is null) return result;
            foreach (var dto in dtos)
            {
                if (TryValidateDto(dto, out var valid, out string err) && valid is not null)
                    result.Add(valid);
                else
                    rejectedReasons?.Add(err);
            }
        }
        catch (Exception ex)
        {
            rejectedReasons?.Add($"JSON parse error: {ex.Message}");
        }
        return result;
    }

    public static IReadOnlyList<CompalDirectEcProfile> LoadFromFileIfPresent(string? filePath = null)
    {
        string path = filePath ?? DefaultExternalRegistryPath;
        try
        {
            if (!File.Exists(path)) return Array.Empty<CompalDirectEcProfile>();
            var rejected = new List<string>();
            var loaded = LoadExternalJson(File.ReadAllText(path), rejected);
            foreach (string err in rejected)
                AppLogger.Log($"[DirectEC-Registry] Skipped invalid external profile: {err}");
            return loaded;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[DirectEC-Registry] Failed to read external profiles ({path}): {ex.Message}");
            return Array.Empty<CompalDirectEcProfile>();
        }
    }
}
