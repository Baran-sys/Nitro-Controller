using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PreySense.Core.Hardware;

/// <summary>
/// Loads optional external Acer device firmware profile overrides from
/// <c>%LocalAppData%\PreySense\device-profiles.json</c> (or in-memory JSON for tests)
/// with strict safety bounds and longest-prefix matching.
/// </summary>
public static class ExternalDeviceCatalog
{
    public const int MinModeChangeSettleMs = 0;
    public const int MaxModeChangeSettleMs = 3000;

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static bool _defaultLoaded;
    private static IReadOnlyList<CatalogEntry> _entries = [];

    public static string DefaultCatalogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PreySense",
        "device-profiles.json");

    public static int LoadedProfileCount
    {
        get
        {
            lock (Gate)
            {
                EnsureDefaultLoadedLocked();
                return _entries.Count;
            }
        }
    }

    public static bool TryResolve(string? modelName, out AcerFirmwareProfile? profile)
    {
        profile = null;
        if (string.IsNullOrWhiteSpace(modelName))
            return false;

        string trimmed = modelName.Trim();
        IReadOnlyList<CatalogEntry> snapshot;
        lock (Gate)
        {
            EnsureDefaultLoadedLocked();
            snapshot = _entries;
        }

        // _entries is kept sorted by ModelPrefix.Length descending, so the first match is the longest prefix.
        foreach (var entry in snapshot)
        {
            if (trimmed.StartsWith(entry.ModelPrefix, StringComparison.OrdinalIgnoreCase))
            {
                profile = entry.Profile;
                return true;
            }
        }

        return false;
    }

    public static bool LoadFromFile(string? path)
    {
        lock (Gate)
        {
            _defaultLoaded = true;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            AppLogger.Log("[Warning] [ExternalDeviceCatalog] Ignoring empty catalog path.");
            return false;
        }

        try
        {
            if (!File.Exists(path))
                return false;

            string json = File.ReadAllText(path);
            return LoadFromJson(json);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[Warning] [ExternalDeviceCatalog] Failed to read '{path}': {ex.Message}");
            return false;
        }
    }

    public static bool LoadFromJson(string? json)
    {
        lock (Gate)
        {
            _defaultLoaded = true;
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            AppLogger.Log("[Warning] [ExternalDeviceCatalog] Ignoring empty JSON catalog.");
            return false;
        }

        try
        {
            var document = JsonSerializer.Deserialize<DeviceCatalogDocument>(json, JsonOptions);
            if (document?.Profiles is null)
            {
                AppLogger.Log("[Warning] [ExternalDeviceCatalog] JSON catalog has no 'profiles' array.");
                return false;
            }

            var parsed = new List<CatalogEntry>(document.Profiles.Count);
            foreach (var dto in document.Profiles)
            {
                if (dto is null || string.IsNullOrWhiteSpace(dto.ModelPrefix))
                {
                    AppLogger.Log("[Warning] [ExternalDeviceCatalog] Skipping profile entry with blank modelPrefix.");
                    continue;
                }

                string prefix = dto.ModelPrefix.Trim();
                var fanStyle = AcerFirmwareProfile.ParseOverride(dto.FanControlStyle);
                int clampedSettleMs = Math.Clamp(
                    dto.ModeChangeSettleMs ?? 0,
                    MinModeChangeSettleMs,
                    MaxModeChangeSettleMs);

                var profile = new AcerFirmwareProfile
                {
                    ModelCode = prefix,
                    Family = string.IsNullOrWhiteSpace(dto.Family) ? null : dto.Family.Trim(),
                    FixedFanSpeeds = fanStyle == FirmwareFanControlStyle.FixedDuty,
                    RequiresBalancedModeReset = dto.RequiresBalancedResetBeforeApply ?? false,
                    ModeChangeSettleMs = clampedSettleMs,
                    SupportsTurboMode = dto.SupportsTurboMode ?? true,
                    SupportsEcoMode = dto.SupportsEcoMode ?? true,
                    SupportsCustomFanControl = dto.SupportsCustomFanControl ?? true,
                    Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                    IsExternalOverride = true
                };

                parsed.Add(new CatalogEntry(prefix, profile));
            }

            // Sort longest prefix first; deduplicate exact prefixes keeping the last declaration.
            var deduped = parsed
                .GroupBy(e => e.ModelPrefix, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .OrderByDescending(e => e.ModelPrefix.Length)
                .ThenBy(e => e.ModelPrefix, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            lock (Gate)
            {
                _entries = deduped;
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[Warning] [ExternalDeviceCatalog] Failed to parse device profile JSON: {ex.Message}");
            return false;
        }
    }

    public static void ClearOverrides()
    {
        lock (Gate)
        {
            _defaultLoaded = true;
            _entries = [];
        }
    }

    public static void ReloadDefault()
    {
        lock (Gate)
        {
            _defaultLoaded = false;
            _entries = [];
            EnsureDefaultLoadedLocked();
        }
    }

    private static void EnsureDefaultLoadedLocked()
    {
        if (_defaultLoaded)
            return;

        _defaultLoaded = true;
        try
        {
            string path = DefaultCatalogPath;
            if (!File.Exists(path))
                return;

            string json = File.ReadAllText(path);
            var document = JsonSerializer.Deserialize<DeviceCatalogDocument>(json, JsonOptions);
            if (document?.Profiles is null)
                return;

            var parsed = new List<CatalogEntry>(document.Profiles.Count);
            foreach (var dto in document.Profiles)
            {
                if (dto is null || string.IsNullOrWhiteSpace(dto.ModelPrefix))
                {
                    AppLogger.Log("[Warning] [ExternalDeviceCatalog] Skipping profile entry with blank modelPrefix.");
                    continue;
                }

                string prefix = dto.ModelPrefix.Trim();
                var fanStyle = AcerFirmwareProfile.ParseOverride(dto.FanControlStyle);
                int clampedSettleMs = Math.Clamp(
                    dto.ModeChangeSettleMs ?? 0,
                    MinModeChangeSettleMs,
                    MaxModeChangeSettleMs);

                var profile = new AcerFirmwareProfile
                {
                    ModelCode = prefix,
                    Family = string.IsNullOrWhiteSpace(dto.Family) ? null : dto.Family.Trim(),
                    FixedFanSpeeds = fanStyle == FirmwareFanControlStyle.FixedDuty,
                    RequiresBalancedModeReset = dto.RequiresBalancedResetBeforeApply ?? false,
                    ModeChangeSettleMs = clampedSettleMs,
                    SupportsTurboMode = dto.SupportsTurboMode ?? true,
                    SupportsEcoMode = dto.SupportsEcoMode ?? true,
                    SupportsCustomFanControl = dto.SupportsCustomFanControl ?? true,
                    Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : dto.Notes.Trim(),
                    IsExternalOverride = true
                };

                parsed.Add(new CatalogEntry(prefix, profile));
            }

            _entries = parsed
                .GroupBy(e => e.ModelPrefix, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.Last())
                .OrderByDescending(e => e.ModelPrefix.Length)
                .ThenBy(e => e.ModelPrefix, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[Warning] [ExternalDeviceCatalog] Failed to load default catalog: {ex.Message}");
        }
    }

    private sealed record CatalogEntry(string ModelPrefix, AcerFirmwareProfile Profile);

    private sealed class DeviceCatalogDocument
    {
        public List<DeviceProfileDto>? Profiles { get; set; }
    }

    private sealed class DeviceProfileDto
    {
        public string? ModelPrefix { get; set; }
        public string? Family { get; set; }
        public string? FanControlStyle { get; set; }
        public bool? RequiresBalancedResetBeforeApply { get; set; }
        public int? ModeChangeSettleMs { get; set; }
        public bool? SupportsTurboMode { get; set; }
        public bool? SupportsEcoMode { get; set; }
        public bool? SupportsCustomFanControl { get; set; }
        public string? Notes { get; set; }
    }
}
