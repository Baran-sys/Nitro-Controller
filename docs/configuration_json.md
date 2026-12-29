# Nitro-Controller settings (`nitro-controller.json`)

Settings and logs are in `C:\ProgramData\Nitro-Controller`, wherever the app is started from, so the lighting task that runs before sign-in finds the same file. Everyone can read the folder; changing a file by hand needs administrator rights, because that task runs as SYSTEM. A folder of that name that other programs could change is renamed and replaced. If the folder cannot be prepared, the files stay next to the executable and the log says why.

If the folder has no `nitro-controller.json` yet, the one next to the executable (up to 3.7.3) or a `preysense.json` (up to 3.6.4) is copied there. The old file stays where it is for going back to an older version, but later changes to it have no effect. Old logs are not moved.

The file stores typed settings, custom tuning values and captured factory defaults. Current application preferences use this JSON store rather than Nitro-Controller registry keys. Windows-owned state remains separate: Run on Startup is a scheduled task, and display/driver/service integrations still access operating-system settings. This file is not an export of that Windows state.

## Format and compatibility

Files must explicitly contain `"SchemaVersion": 2`. Version 1 is not migrated. Older files, unsupported future versions and files without a version are rejected without rewriting or deleting them. A missing file starts with fresh version 2 defaults in memory; loading alone does not create the file. An older build may not understand version 2 names, so do not use the new file with an older executable.

Saved files use two-space indentation, stable section/property ordering and consistent line breaks. CPU settings appear together, followed by GPU settings; captured factory profiles are ordered Quiet, Eco, Balanced, Performance, Turbo. Null tuning values stay null and explicit zero values stay zero. Unknown properties at the root, Tuning and individual tuning-profile levels are preserved during supported-version saves.

Current serialized names are `CpuTurboTimeLimitSeconds`, `GpuPowerOffsetWatts`, `GpuNominalPowerWatts`, `BackgroundOpacityPercent` and `TextOpacityPercent`. These names describe time, offsets and opacity directly. Old spellings are not imported or renamed.

Writes go through a temporary file in the same directory and replace/move into place only after validation. Malformed JSON and invalid or unsupported settings report errors; the service does not search other folders for another settings file. If the file is damaged, the app offers to start with default settings and keeps the damaged file next to it as `nitro-controller.damaged-<date>.json`. There are no automatic `.bak` files. Back up a file yourself before manual edits, or use the export and import buttons in Settings. Editing the file does not directly invoke hardware writes; the app loads settings at startup or explicit reload.
Identical saves leave the file untouched. Before skipping a write, the service checks its existing contents, so deleting or externally editing the file does not cause an explicit save to be silently ignored. Validation and caller-object isolation still apply.


## Main sections

| Section | Purpose |
| --- | --- |
| `General` | Language (`en-US`, `zh-CN`, `hi-IN`, `es-ES`, `fr-FR`, `tr-TR`), theme, blur, Acer-service preference, tuning enable flag, Anti-Cheat Safe Mode, adaptive idle polling, hotkeys, Mode key action, notifications and automation rules. |
| `Display` | Automatic refresh-rate and LCD Overdrive preferences. |
| `Battery` | Charge-limit, USB power-off charging, Windows Energy Saver, power-loss downgrade and auto-hibernate preferences. |
| `Session` | Desired power modes for the session, AC and battery, plus GPU-mode preference. Mode codes: 0 Quiet, 1 Balanced, 4 Performance, 5 Turbo, 6 Eco. |
| `Tuning` | Optional global controls, per-mode user profiles and separately captured factory defaults. |
| `Fans` | Per-mode Auto/Max/Custom fan control, CPU and GPU curve points, ramp and hysteresis values, calibration results and Direct-EC settings. See [Custom fans](fan_control.md#json-storage). |
| `Lighting` | Keyboard, cover and other device effects, per-mode colors, brightness, speed and timeout preferences. |
| `Overlay` | Visibility, theme, FPS, scale, opacity, position and selected metric slots. |
| `Games` | Per-game profiles, matched by the full path of the game's executable. |

`nitro-controller.schema.json` lists every field with its range and default. Only `SchemaVersion` is required; a missing section is filled with defaults when the file is loaded.

A preference is a desired setting, not confirmation of a live hardware reading. The application verifies hardware operations separately.

## USB power-off charging

`Battery.UsbPowerOffChargingCutoffPercent` defaults to `0` (disabled). Choose `10`, `20` or `30` to keep the supported charging USB port powered while the laptop is shut down, until the laptop battery reaches that percentage. This can charge a phone or accessory without running the laptop, but uses laptop battery power. It does not change how the laptop battery itself charges. Firmware and a compatible USB charging port are required.

The Settings slider uses 0 for Disabled and 10/20/30% for the cutoff. It applies the setting through Acer APGE WMI and verifies firmware readback before saving it. The saved preference is reapplied on startup/resume; unsupported or unconfirmed operations report N/A rather than claiming success. The slider displays the saved preference, not a live hardware reading. Apply or readback failures also show an inline `USB charging: N/A.` message. A successful verified write clears that message. The disabled flag is accepted only within recognized firmware response payloads; unknown packets remain unavailable.

## Tuning values

The five user profiles are `Quiet`, `Eco`, `Balanced`, `Performance` and `Turbo`. Unset numeric values remain null. The editor may display captured factory values for an unset draft; only Save persists a custom value. Apply writes the selected controls to hardware, while Save also stores them. Incomplete enabled controls cannot be applied.

| Profile field | Meaning |
| --- | --- |
| `ApplyCpuLimits` | Whether this profile's CPU limits should be applied. |
| `CpuPl1Watts` | Sustained CPU power selection (5–300 W). |
| `CpuPl2Watts` | Burst CPU power selection (5–300 W, at least PL1). |
| `CpuTurboTimeLimitSeconds` | Turbo time-window selection; **449 means Infinite**, not literal seconds. |
| `ApplyCpuBoost` | Whether this profile's CPU boost mode should be applied. |
| `CpuBoostMode` | Windows PERFBOOSTMODE, 0–6. |
| `CpuBoost` | Retained legacy on/off field within supported-version profiles; `CpuBoostMode` takes priority. |
| `ApplyGpuLimits` | Whether this profile's GPU offsets should be applied. |
| `GpuPowerOffsetWatts` | Acer GPU base-power offset (CT), 0–100 W in steps of 5. |
| `GpuDynamicBoostWatts` | Separate Dynamic Boost offset, 0–25 W in steps of 5. |
| `PlatformPowerOffsetWatts` | Separate Acer platform-power offset (CP), 0–100 W in steps of 5. |
| `GpuNominalPowerWatts` | Arithmetic reference from the verified GPU baseline plus GPU offsets. **Not measured draw or an enforced power-limit reading.** Null when the baseline is unavailable. |
| `WindowsPowerModeOverride` | Windows power mode used with this Acer mode: 0 efficiency, 1 balanced, 2 performance. Null follows the Acer mode. |
| `GpuCoreClockOffsetMhz` | NVIDIA core clock offset, −200 to 250 MHz in steps of 10. |
| `GpuMemoryClockOffsetMhz` | NVIDIA memory clock offset, −500 to 1000 MHz in steps of 50. |
| `ApplyGpuClockOffsets` | Whether the two clock offsets should be applied. |
| `ApplyGpuClockLock` | Whether the GPU frequency ceiling should be applied. |
| `GpuClockLockWatts` | Slider value (35–140 W) from which the ceiling was estimated. |
| `GpuFrequencyCeilingMhz` | Highest GPU clock allowed through NVML. |
| `GpuThermalTargetCelsius` | NVIDIA thermal target, limited to the range the driver reports. |

`FactoryDefaults` is a separate map of factory mode records. Missing records are filled by the app's calibration path; they do not populate saved user profiles. When the driver cannot read the firmware's own values, built-in estimates are stored instead. See [Driver tuning](driver_tuning.md#factory-calibration). CPU-only capture can be complete without GPU ERM4 fields; GPU tuning requires the GPU fields. `FactoryStaticCpuPl1Watts` and `FactoryStaticCpuPl2Watts` store global MSR limits used by the existing tuning policy. `GpuBasePowerWatts` is verified baseline metadata, not a live board-power sample.

Global PROCHOT fields are `ApplyProchotOffset`, `ProchotOffsetCelsius`, `FactoryProchotOffsetCelsius`, `FactoryProchotOffsetLocked` and `FactoryTjMaxCelsius`. Offsets are 0–63 °C below Tj-Max. They are not per-mode values. An unreadable value is null; a locked or unavailable control is disabled. CPU boost is per-mode only (`CpuBoostMode` on each profile).

Example of an unset user profile (an excerpt; other nullable fields are left out):

```json
{
  "ApplyCpuLimits": false,
  "CpuPl1Watts": null,
  "CpuPl2Watts": null,
  "CpuTurboTimeLimitSeconds": null,
  "CpuBoostMode": null,
  "CpuBoost": null,
  "ApplyGpuLimits": false,
  "GpuPowerOffsetWatts": null,
  "GpuDynamicBoostWatts": null,
  "PlatformPowerOffsetWatts": null,
  "GpuNominalPowerWatts": null
}
```

### CPU speed limit

`Tuning.CpuMaxFrequencyMhz` (1000-6000, `null` = no limit) caps the CPU frequency through the active Windows power plan while tuning is on, on battery and charger. In a game profile the same key overrides it while the game runs: `null` follows the tuning setting and `0` means no limit. A lower limit already set in Windows stays. The earlier Windows values are kept in `cpu-frequency-backup.json` next to the settings and return when the app closes, or at the next start after a crash. A value changed by hand in the meantime is left alone.

### Cores on battery

`Battery.CorePolicy` is `Windows` (left alone), `PreferEfficiency` or `OnlyEfficiency`. It changes the battery values of the active Windows power plan, only on CPUs with P-cores and E-cores. The earlier values are kept in `battery-cores-backup.json` and return like those of the CPU speed limit.

### MSI Afterburner and ThrottleStop

While MSI Afterburner is running, the app does not write GPU core and memory clocks or the GPU frequency ceiling. While ThrottleStop is running, it does not write PL1, PL2, Tau or CPU boost, and Smart Boost does not lower CPU boost. Power modes, fans and lighting keep working. The tuning window says who manages what. Two switches in `General` change this:

- `ManageGpuClocksWithAfterburner`: keep writing GPU clocks while MSI Afterburner is running (off by default).
- `ManageCpuLimitsWithThrottleStop`: keep writing CPU limits and boost while ThrottleStop is running (off by default).

Closing the other program writes nothing by itself. The saved values return with **Apply now** in the tuning window or with the next mode change.

## Overlay layout

`ScalePercent` is 50–200. `BackgroundOpacityPercent` and `TextOpacityPercent` are 0–100, where 0 is transparent. Position presets use Left/Center/Right and Top/Center/Bottom. Each entry in `Slots` chooses `CpuMetric`, `GpuMetric` and `ShowGraph`. `None` requests no sensor for that column. Turning a graph off does not disable its numeric metric's collection. Missing sensor readings display N/A.


The fields below are in the `Overlay` section. The overlay window has a slider for the corner radius; the rest can only be changed in JSON. Close Nitro-Controller before editing the file, then restart it. Colors use `#RRGGBB`. Switching the overlay theme (Dark or White) in the app replaces the colors, both opacity values and the shading setting with that theme's values.

| Field | Default | Meaning |
|---|---|---|
| `BackgroundColorHex` | `#000000` | Background color. |
| `CpuTextColorHex` / `GpuTextColorHex` | `#FFFFFF` / `#FFFFFF` | CPU and GPU row colors. |
| `CpuGraphColorHex` / `GpuGraphColorHex` | `#2C7CB4` / `#3AAA54` | CPU and GPU graph colors, including their translucent fill. |
| `CornerRadiusPixels` | `6` | Rounded corners, 0–16 base overlay pixels; scales with the overlay. Set 0 for square corners. |
| `GraphLineWidthPixels` | `1.5` | Graph stroke width, 0.5–4 screen pixels. |
| `ShowBackgroundShading` | `false` | Adds a subtle top highlight and bottom shading. |

The overlay uses per-pixel transparency; pixels outside the rounded boundary remain transparent, including when dragging. Invalid colors or ranges are rejected rather than silently replaced.

## Game profiles

Each entry in `Games` names an executable and the settings to use while that game runs: performance mode, fan mode, keyboard light off, CPU boost, CPU and GPU limits, LCD Overdrive, GPU thermal target and DTS preset. What the profile changed is restored after the game closes. **Scan** in the Games window adds installed games from Steam, Epic, GOG and Xbox. Some names differ from the tuning profiles: a game profile uses `TauSeconds` and `GpuDeltaWatts`.

## Automation rules

`General.AutomationRules` holds rules that run once each time their trigger becomes true; `General.AutomationEnabled` turns them on. Rules can be made in the app or in JSON. If two rules that apply at the same time change the same thing, the one with the higher `Priority` wins. A time window is written like `22:00-07:00` and may pass midnight. Several process names are separated by commas or semicolons.

The accompanying `nitro-controller.schema.json` lists supported fields, descriptive titles, units, nullability and validation ranges. It describes the canonical version 2 file format.
