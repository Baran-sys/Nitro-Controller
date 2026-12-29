using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NitroController.Core.Configuration
{
    /// <summary>
    /// Thread-safe configuration service providing typed access, atomic saves,
    /// validation, and isolated file storage strictly in `nitro-controller.json` in <see cref="DataFolder"/>.
    /// </summary>
    public sealed class ConfigurationService
    {
        public const string ConfigFileName = "nitro-controller.json";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            WriteIndented = true,
            IndentSize = 2,
            NewLine = "\n",
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never
        };

        private static readonly Lazy<ConfigurationService> _instance = new(() => new ConfigurationService(), System.Threading.LazyThreadSafetyMode.PublicationOnly); // A failed load is tried again.
        public static ConfigurationService Instance => _instance.Value;

        private readonly object _gate = new();
        private readonly string _configFilePath;
        private NitroControllerConfig _currentConfig;
        private string? _persistedJson;

        public string ConfigPath => _configFilePath;

        public ConfigurationService(string? customPath = null)
        {
            _configFilePath = ResolveConfigPath(customPath);
            _currentConfig = LoadOrInitialize();
        }

        private static string ResolveConfigPath(string? customPath)
        {
            if (!string.IsNullOrWhiteSpace(customPath)) return customPath;
            if (DataFolder.Current is not { } folder) return PathNextToTheApp();

            string path = Path.Combine(folder, ConfigFileName);
            // Older versions kept the file next to the exe. It is copied once and stays there for going back.
            return File.Exists(path) ? path : LegacyFiles.Adopt(path, PathNextToTheApp());
        }

        private static string PathNextToTheApp()
        {
            string baseDirConfig = Path.Combine(AppContext.BaseDirectory, ConfigFileName);
            string baseDirLegacy = Path.Combine(AppContext.BaseDirectory, LegacyFiles.ConfigFileName);
            if (File.Exists(baseDirConfig) || File.Exists(baseDirLegacy))
                return LegacyFiles.Adopt(baseDirConfig, baseDirLegacy);

            string currentDir = Directory.GetCurrentDirectory();
            string currentDirConfig = Path.Combine(currentDir, ConfigFileName);
            string currentDirLegacy = Path.Combine(currentDir, LegacyFiles.ConfigFileName);
            if (File.Exists(currentDirConfig) || File.Exists(currentDirLegacy))
                return LegacyFiles.Adopt(currentDirConfig, currentDirLegacy);

            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrEmpty(winDir) && currentDir.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
                return baseDirConfig;

            return currentDirConfig;
        }

        /// <summary>
        /// Gets a clone of the currently loaded configuration.
        /// Changes to the returned object do not affect the active configuration
        /// until persisted via <see cref="Save(NitroControllerConfig)"/> or <see cref="Update(Action{NitroControllerConfig})"/>.
        /// </summary>
        public NitroControllerConfig GetCurrent()
        {
            lock (_gate)
            {
                return Clone(_currentConfig);
            }
        }

        /// <summary>
        /// Reloads configuration strictly from disk. If the file does not exist,
        /// returns default configuration. Malformed JSON throws an InvalidOperationException with details.
        /// </summary>
        public NitroControllerConfig Reload()
        {
            lock (_gate)
            {
                _currentConfig = LoadOrInitialize();
                return Clone(_currentConfig);
            }
        }

        /// <summary>
        /// Validates and saves the entire configuration atomically.
        /// Writes to a temporary file in the same directory, then replaces `nitro-controller.json`.
        /// </summary>
        public void Save(NitroControllerConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));

            lock (_gate)
            {
                Validate(config);
                // Own the saved graph once: callers and mutators may retain their objects.
                var snapshot = Clone(config);
                string json = SerializeForFile(snapshot);
                if (IsAlreadyPersisted(json))
                {
                    _currentConfig = snapshot;
                    return;
                }

                AtomicJsonDocumentStore.WriteAtomic(_configFilePath, json, ConfigFileName);
                _currentConfig = snapshot;
                _persistedJson = json;
            }
        }

        private bool IsAlreadyPersisted(string json)
        {
            if (!string.Equals(json, _persistedJson, StringComparison.Ordinal) || !File.Exists(_configFilePath))
                return false;
            // Explicit saves must still honor the caller's desired state if another
            // process edited the file. The optimization skips writes, not that check.
            try { return string.Equals(File.ReadAllText(_configFilePath), json, StringComparison.Ordinal); }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>
        /// Mutates the active configuration in a safe transaction, preserving unrelated sections,
        /// validates, and persists atomically.
        /// </summary>
        public void Update(Action<NitroControllerConfig> mutator)
        {
            if (mutator == null) throw new ArgumentNullException(nameof(mutator));

            lock (_gate)
            {
                var draft = Clone(_currentConfig);
                mutator(draft);
                Save(draft);
            }
        }

        /// <summary>
        /// Restores documented defaults and persists to disk.
        /// </summary>
        public NitroControllerConfig ResetToDefaults()
        {
            lock (_gate)
            {
                var defaults = new NitroControllerConfig();
                Save(defaults);
                return defaults;
            }
        }

        /// <summary>
        /// Exports the active configuration to the specified file path in indented JSON format.
        /// </summary>
        public void ExportToFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("Export file path cannot be empty.", nameof(filePath));

            lock (_gate)
            {
                var snapshot = Clone(_currentConfig);
                string json = SerializeForFile(snapshot);
                string? dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                File.WriteAllText(filePath, json);
            }
        }

        /// <summary>
        /// Imports and validates a configuration from the specified JSON file,
        /// updates the active configuration and persists it to nitro-controller.json.
        /// </summary>
        public NitroControllerConfig ImportFromFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                throw new FileNotFoundException($"Configuration file not found: '{filePath}'", filePath);

            string json = File.ReadAllText(filePath);
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("The configuration file is empty.");

            NitroControllerConfig imported;
            try { imported = Parse(json); }
            catch (JsonException ex)
            {
                throw new InvalidOperationException($"Invalid configuration JSON format: {ex.Message}", ex);
            }

            lock (_gate)
            {
                KeepMeasuredValues(_currentConfig, imported);
                Save(imported);
            }
            return imported;
        }

        /// <summary>
        /// What was measured on this laptop is not a preference. The values of the laptop the file came from would
        /// become its factory limits, and since they look complete they would never be measured again.
        /// </summary>
        private static void KeepMeasuredValues(NitroControllerConfig own, NitroControllerConfig imported)
        {
            if (own.Tuning.HasFactoryDefaults)
            {
                imported.Tuning.FactoryDefaults = Clone(own).Tuning.FactoryDefaults;
                imported.Tuning.FactoryStaticCpuPl1Watts = own.Tuning.FactoryStaticCpuPl1Watts;
                imported.Tuning.FactoryStaticCpuPl2Watts = own.Tuning.FactoryStaticCpuPl2Watts;
                imported.Tuning.FactoryProchotOffsetCelsius = own.Tuning.FactoryProchotOffsetCelsius;
                imported.Tuning.FactoryProchotOffsetLocked = own.Tuning.FactoryProchotOffsetLocked;
                imported.Tuning.FactoryTjMaxCelsius = own.Tuning.FactoryTjMaxCelsius;
            }
            imported.Tuning.GpuBasePowerWatts = own.Tuning.GpuBasePowerWatts ?? imported.Tuning.GpuBasePowerWatts;
            imported.Fans.Calibration = Clone(own).Fans.Calibration ?? imported.Fans.Calibration;
        }

        /// <summary>
        /// Validates values against safe operational boundaries.
        /// Throws ArgumentOutOfRangeException or FormatException on violation.
        /// </summary>
        public static void Validate(NitroControllerConfig config)
        {
            if (config.SchemaVersion != NitroControllerConfig.CurrentSchemaVersion)
                throw new ArgumentOutOfRangeException(nameof(config.SchemaVersion),
                    $"This build requires SchemaVersion {NitroControllerConfig.CurrentSchemaVersion}; older and newer configuration files are not migrated.");

            if (config.Tuning.ProchotOffsetCelsius is < 0 or > 63 || config.Tuning.FactoryProchotOffsetCelsius is < 0 or > 63)
                throw new ArgumentOutOfRangeException("Tuning.ProchotOffsetCelsius", "PROCHOT offset must be between 0 and 63°C.");
            if (config.Tuning.ApplyProchotOffset && config.Tuning.ProchotOffsetCelsius is null)
                throw new ArgumentException("Enter a PROCHOT offset, or turn its switch off.");

            // Tuning validation
            ValidateModeTuning("Quiet", config.Tuning.Quiet);
            ValidateModeTuning("Eco", config.Tuning.Eco);
            ValidateModeTuning("Balanced", config.Tuning.Balanced);
            ValidateModeTuning("Performance", config.Tuning.Performance);
            ValidateModeTuning("Turbo", config.Tuning.Turbo);
            config.Tuning.FactoryDefaults ??= new();
            if (config.Tuning.FactoryDefaults is { Count: > 0 })
            {
                foreach (var entry in config.Tuning.FactoryDefaults)
                    NormalizeModeTuning(entry.Value);
                if (!config.Tuning.HasFactoryDefaults)
                    throw new ArgumentException("Factory defaults are incomplete for one or more modes.");
                foreach (var entry in config.Tuning.FactoryDefaults)
                    ValidateModeTuning("FactoryDefaults." + entry.Key, entry.Value);
            }
            if (config.Tuning.FactoryStaticCpuPl1Watts is not null || config.Tuning.FactoryStaticCpuPl2Watts is not null)
            {
                if (!config.Tuning.HasFactoryStaticCpuLimits)
                    throw new ArgumentException("FactoryStaticCpuPl1Watts/FactoryStaticCpuPl2Watts must both be valid PL1/PL2 watts.");
            }

            if (config.Battery.UsbPowerOffChargingCutoffPercent is not (0 or 10 or 20 or 30))
                throw new ArgumentOutOfRangeException(nameof(config.Battery.UsbPowerOffChargingCutoffPercent), "USB power-off charging cutoff must be 0, 10, 20 or 30 percent.");

            // Session validation
            if (config.Session.ActivePowerMode is not (0 or 1 or 4 or 5 or 6))
                throw new ArgumentOutOfRangeException(nameof(config.Session.ActivePowerMode), "ActivePowerMode must be 0, 1, 4, 5, or 6.");

            if (config.Session.GpuModePreference is < 0 or > 2)
                throw new ArgumentOutOfRangeException(nameof(config.Session.GpuModePreference), "GpuModePreference must be 0, 1, or 2.");

            // Overlay validation
            if (!Enum.IsDefined(config.Overlay.Theme))
                throw new ArgumentOutOfRangeException("Overlay.Theme", "Choose Dark or White.");

            if (config.Overlay.ScalePercent is < 50 or > 200)
                throw new ArgumentOutOfRangeException(nameof(config.Overlay.ScalePercent), "Overlay scale percent must be between 50 and 200.");

            if (config.Overlay.BackgroundAlphaPercent is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Overlay.BackgroundAlphaPercent), "Overlay background alpha must be between 0 and 100.");

            if (config.Overlay.TextAlphaPercent is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Overlay.TextAlphaPercent), "Overlay text alpha must be between 0 and 100.");

            foreach (string color in new[] { config.Overlay.BackgroundColorHex, config.Overlay.CpuTextColorHex,
                config.Overlay.GpuTextColorHex, config.Overlay.CpuGraphColorHex, config.Overlay.GpuGraphColorHex })
                if (color == null || color.Length != 7 || color[0] != '#' ||
                    !uint.TryParse(color.AsSpan(1), System.Globalization.NumberStyles.AllowHexSpecifier,
                        System.Globalization.CultureInfo.InvariantCulture, out _))
                    throw new ArgumentException("Overlay colors must use #RRGGBB hexadecimal notation.");
            if (config.Overlay.CornerRadiusPixels is < 0 or > 16)
                throw new ArgumentOutOfRangeException(nameof(config.Overlay.CornerRadiusPixels), "Overlay corner radius must be 0-16 base pixels.");
            if (!float.IsFinite(config.Overlay.GraphLineWidthPixels) || config.Overlay.GraphLineWidthPixels is < 0.5f or > 4f)
                throw new ArgumentOutOfRangeException(nameof(config.Overlay.GraphLineWidthPixels), "Overlay graph line width must be 0.5-4 screen pixels.");

            if (config.Overlay.Slots == null)
                config.Overlay.Slots = new System.Collections.Generic.List<OverlaySlotConfig>();

            foreach (var slot in config.Overlay.Slots)
            {
                if (slot == null) throw new ArgumentNullException(nameof(slot), "Overlay slot cannot be null.");
                slot.CpuMetric = NitroController.Core.Services.TelemetrySelection.NormalizeCpu(slot.CpuMetric);
                slot.GpuMetric = NitroController.Core.Services.TelemetrySelection.NormalizeGpu(slot.GpuMetric);
            }

            // Lighting validation
            if (config.Lighting.ModeBrightness is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.ModeBrightness), "Mode brightness must be 0-100.");
            config.Lighting.PowerModeColors ??= new();
            NitroController.Rgb.OemLightingController.Validate(new DeviceLightingConfig { PowerModeColors = config.Lighting.PowerModeColors });
            config.Lighting.Devices ??= new();
            if (config.Lighting.Devices.Count > 128) throw new ArgumentException("Too many lighting device profiles.");
            foreach (var profile in config.Lighting.Devices.Values) NitroController.Rgb.OemLightingController.Validate(profile);
            if (config.Lighting.Keyboard.Brightness is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.Keyboard.Brightness), "Keyboard brightness must be 0-100.");

            if (config.Lighting.Keyboard.Speed is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.Keyboard.Speed), "Keyboard speed must be 0-100.");

            if (config.Lighting.Keyboard.SelectedZone is < 1 or > 4)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.Keyboard.SelectedZone), "Selected zone must be 1-4.");

            if (config.Lighting.Cover.Brightness is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.Cover.Brightness), "Cover brightness must be 0-100.");

            if (config.Lighting.Cover.Speed is < 0 or > 100)
                throw new ArgumentOutOfRangeException(nameof(config.Lighting.Cover.Speed), "Cover speed must be 0-100.");

            if (config.Fans?.HardOverrideCpuTempC is < 75 or > 100)
                throw new ArgumentOutOfRangeException("Fans.HardOverrideCpuTempC", "Hard override CPU temperature must be between 75°C and 100°C.");
            if (config.Fans?.HardOverrideGpuTempC is < 68 or > 95)
                throw new ArgumentOutOfRangeException("Fans.HardOverrideGpuTempC", "Hard override GPU temperature must be between 68°C and 95°C.");

            config.Fans?.Calibration?.Normalize();
        }

        private static void ValidateModeTuning(string modeName, ModeTuningConfig mode)
        {
            NormalizeModeTuning(mode);

            if (mode.CpuPl1Watts is < 5 or > 300)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.CpuPl1Watts", $"PL1 for {modeName} must be between 5W and 300W.");

            if (mode.CpuPl2Watts is < 5 or > 300)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.CpuPl2Watts", $"PL2 for {modeName} must be between 5W and 300W.");

            if (mode.CpuPl1Watts.HasValue && mode.CpuPl2Watts.HasValue && mode.CpuPl2Watts < mode.CpuPl1Watts)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.CpuPl2Watts", $"PL2 for {modeName} must be greater than or equal to PL1.");

            if (mode.TauSeconds is < 0 or > 449)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.TauSeconds", $"Tau for {modeName} must be between 0s and 449s.");

            if (mode.CpuBoostMode is < 0 or > 6)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.CpuBoostMode", $"CpuBoostMode for {modeName} must be between 0 and 6.");

            if (mode.GpuWatts is < 1 or > 999)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.GpuWatts", $"GPU target watts for {modeName} must be between 1W and 999W.");

            if (mode.GpuDeltaWatts is < 0
                || mode.GpuDeltaWatts > Hardware.DriverFactoryCalibration.MaxGpuDeltaWatts
                || (mode.GpuDeltaWatts is int delta && delta % 5 != 0))
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.GpuDeltaWatts",
                    $"GPU delta for {modeName} must be 0–{Hardware.DriverFactoryCalibration.MaxGpuDeltaWatts}W in steps of 5.");

            if (mode.GpuDynamicBoostWatts is int db && !Hardware.DriverFactoryCalibration.IsLegalGpuDynamicBoost(db))
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.GpuDynamicBoostWatts",
                    $"GPU dynamic boost for {modeName} must be 0–{Hardware.DriverFactoryCalibration.MaxGpuDynamicBoostWatts}W in steps of 5.");

            if (mode.PlatformPowerOffsetWatts is < 0 or > 100 || (mode.PlatformPowerOffsetWatts is int platform && platform % 5 != 0))
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.PlatformPowerOffsetWatts", $"Platform power offset for {modeName} must be 0–100W in steps of 5.");

            if (mode.GpuCoreClockOffsetMhz is < -200 or > 250)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.GpuCoreClockOffsetMhz",
                    $"GPU core clock offset for {modeName} must be between -200MHz and +250MHz.");

            if (mode.GpuMemoryClockOffsetMhz is < -500 or > 1000)
                throw new ArgumentOutOfRangeException($"Tuning.{modeName}.GpuMemoryClockOffsetMhz",
                    $"GPU memory clock offset for {modeName} must be between -500MHz and +1000MHz.");
        }

        /// <summary>Promotes legacy boost bools and snaps factory GPU offsets to apply-legal steps.</summary>
        private static void NormalizeModeTuning(ModeTuningConfig mode)
        {
            if (mode.CpuBoostMode is null && mode.CpuBoost is bool legacyBoost)
                mode.CpuBoostMode = legacyBoost ? 1 : 0;
            if (mode.CpuBoostMode is int boost)
            {
                mode.CpuBoostMode = Math.Clamp(boost, 0, 6);
                mode.CpuBoost = mode.CpuBoostMode > 0;
            }

            if (mode.GpuDeltaWatts is int rawDelta)
                mode.GpuDeltaWatts = Hardware.DriverFactoryCalibration.SnapGpuDelta(rawDelta);
            if (mode.GpuDynamicBoostWatts is int rawDb)
                mode.GpuDynamicBoostWatts = Hardware.DriverFactoryCalibration.SnapGpuDynamicBoost(rawDb);
            if (mode.PlatformPowerOffsetWatts is int rawPlatform)
                mode.PlatformPowerOffsetWatts = Hardware.DriverFactoryCalibration.SnapPlatformPowerOffset(rawPlatform);

            if (mode.GpuCoreClockOffsetMhz is int rawCore)
                mode.GpuCoreClockOffsetMhz = Math.Clamp((int)Math.Round(rawCore / 10.0) * 10, -200, 250);
            if (mode.GpuMemoryClockOffsetMhz is int rawMem)
                mode.GpuMemoryClockOffsetMhz = Math.Clamp((int)Math.Round(rawMem / 50.0) * 50, -500, 1000);
        }

        /// <summary>True when the file was read but its content cannot be used. A locked or unreadable file is not damaged.</summary>
        public static bool IsDamaged(Exception exception) =>
            exception is InvalidOperationException { InnerException: { } inner }
            && inner is not (IOException or UnauthorizedAccessException or System.Security.SecurityException);

        /// <summary>
        /// Keeps the damaged settings file under another name and writes default settings.
        /// Safe Mode stays on unless the old file clearly says it was off. Returns the kept file.
        /// </summary>
        public static string StartOver(string? customPath = null)
        {
            string path = ResolveConfigPath(customPath);
            string old = AtomicJsonDocumentStore.ReadAllText(path);
            bool safeModeWasOff = System.Text.RegularExpressions.Regex.IsMatch(old, "\"AntiCheatSafeMode\"\\s*:\\s*false");

            string kept = Path.Combine(Path.GetDirectoryName(path) ?? ".",
                $"{Path.GetFileNameWithoutExtension(path)}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Move(path, kept);
            try
            {
                var defaults = new NitroControllerConfig();
                defaults.General.AntiCheatSafeMode = !safeModeWasOff;
                AtomicJsonDocumentStore.WriteAtomic(path, SerializeForFile(defaults), ConfigFileName);
            }
            catch
            {
                if (!File.Exists(path)) File.Move(kept, path);
                throw;
            }
            return kept;
        }

        private NitroControllerConfig LoadOrInitialize()
        {
            if (!File.Exists(_configFilePath))
            {
                _persistedJson = null;
                return new NitroControllerConfig();
            }

            try
            {
                string json = AtomicJsonDocumentStore.ReadAllText(_configFilePath);
                var loaded = Parse(json);
                _persistedJson = json;
                return loaded;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to load configuration file '{_configFilePath}': {ex.Message}", ex);
            }
        }

        /// <summary>Reads and validates configuration JSON the same way for the settings file and for imported files.</summary>
        private static NitroControllerConfig Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty(nameof(NitroControllerConfig.SchemaVersion), out var version) ||
                !version.TryGetInt32(out int schemaVersion) || schemaVersion != NitroControllerConfig.CurrentSchemaVersion)
                throw new InvalidDataException($"This build requires an explicit SchemaVersion {NitroControllerConfig.CurrentSchemaVersion}; existing files are not migrated.");
            var loaded = JsonSerializer.Deserialize<NitroControllerConfig>(json, SerializerOptions);
            if (loaded == null)
                throw new InvalidDataException("Deserialized configuration was null.");

            // Populate missing sub-objects if user JSON omitted them
            loaded.General ??= new GeneralConfig();
            loaded.General.AutomationRules ??= new();
            loaded.Display ??= new DisplayConfig();
            loaded.Display.PerMonitorRefreshRates ??= new();
            loaded.Battery ??= new BatteryConfig();
            loaded.Session ??= new SessionConfig();
            loaded.Tuning ??= new TuningConfig();
            loaded.Tuning.FactoryDefaults ??= new();
            loaded.Fans ??= new FanConfig();
            loaded.Lighting ??= new LightingConfig();
            loaded.Overlay ??= new OverlayConfig();
            loaded.Games ??= new GamesConfig();
            loaded.Games.Profiles ??= new();

            loaded.Tuning.Quiet ??= new ModeTuningConfig();
            loaded.Tuning.Eco ??= new ModeTuningConfig();
            loaded.Tuning.Balanced ??= new ModeTuningConfig();
            loaded.Tuning.Performance ??= new ModeTuningConfig();
            loaded.Tuning.Turbo ??= new ModeTuningConfig();

            loaded.Lighting.Keyboard ??= new KeyboardLightingConfig();
            loaded.Lighting.Cover ??= new CoverLightingConfig();
            loaded.Lighting.PowerModeColors ??= new();
            loaded.Lighting.Devices ??= new();

            loaded.Overlay.Slots ??= OverlayConfig.CreateDefaultSlots();

            NormalizeModeTuning(loaded.Tuning.Quiet);
            NormalizeModeTuning(loaded.Tuning.Eco);
            NormalizeModeTuning(loaded.Tuning.Balanced);
            NormalizeModeTuning(loaded.Tuning.Performance);
            NormalizeModeTuning(loaded.Tuning.Turbo);
            if (loaded.Tuning.FactoryDefaults is { Count: > 0 })
            {
                foreach (var entry in loaded.Tuning.FactoryDefaults.Values)
                    NormalizeModeTuning(entry);
            }
            // Drop retired root Tuning.CpuBoostMode; boost is per-mode only.
            loaded.Tuning.AdditionalSettings?.Remove("CpuBoostMode");

            Validate(loaded);
            return loaded;
        }

        private static string SerializeForFile(NitroControllerConfig config)
        {
            // The caller passes an owned, validated snapshot; no second deep clone is needed.
            string[] modeOrder = ["Quiet", "Eco", "Balanced", "Performance", "Turbo"];
            var defaults = config.Tuning.FactoryDefaults;
            config.Tuning.FactoryDefaults = modeOrder.Where(defaults.ContainsKey)
                .Concat(defaults.Keys.Except(modeOrder).Order(StringComparer.Ordinal))
                .ToDictionary(mode => mode, mode => defaults[mode]);
            return JsonSerializer.Serialize(config, SerializerOptions);
        }

        private static NitroControllerConfig Clone(NitroControllerConfig source)
        {
            string json = JsonSerializer.Serialize(source, SerializerOptions);
            return JsonSerializer.Deserialize<NitroControllerConfig>(json, SerializerOptions)!;
        }
    }
}
