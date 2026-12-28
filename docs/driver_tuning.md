# Driver tuning

Nitro-Controller applies per-mode CPU power limits on Intel CPUs, and per-mode GPU settings on NVIDIA GPUs.

## Drivers

| Driver | Used for | Where it comes from |
| --- | --- | --- |
| **PawnIO** | Intel CPU limits, reading the PROCHOT offset, CPU package power, voltage, clocks and temperature; AMD CPU temperature | Installed separately. Settings offers a one-click installer. The app carries the signed `IntelMSR` and `AMDFamily17` modules. |
| **PreySenseDriver** | Direct-EC fan control only, loaded when that is used | Bundled |
| NVAPI / NVML | GPU clock offsets, clock ceiling, thermal target | NVIDIA display driver |

Without PawnIO, CPU limits and the PROCHOT offset are unavailable; GPU clocks and the thermal target still work. Anti-Cheat Safe Mode turns off both kernel drivers.

PawnIO gives the app access to CPU registers (MSR) but not to physical memory. This has these effects:

- CPU limits are written to MSR `0x610` only. The MCHBAR copy of the package limits is not read or written.
- Acer's ERM4 (`"Predator"`) profile table cannot be read. GPU Delta, Dynamic Boost and Platform Offset need that table, so new installations show the GPU clock ceiling instead.
- Factory calibration uses the fallback described below.

The signed `IntelMSR` module can read the PROCHOT offset (MSR `0x1A2`) but refuses to change it, so the app shows it as **Read only**.

The code for ERM4 and MCHBAR is still in the repository, but the current driver cannot reach it.

**AMD:** the bundled AMD module can read the CPU temperature but has no write function. CPU power limits and the PROCHOT offset are not applied on AMD.

## Enablement and persistence

Enable Tuning is stored as `General.HardwareTuningEnabled` in `nitro-controller.json`. When it is on, mode changes, AC/battery source profiles, startup, and resume apply that mode's saved values from JSON. Unsaved editor values are not used for automatic restores.

- **Apply** writes the current editor values to hardware.
- **Save** applies those values and persists the mode profile after a successful driver transaction.
- **Reset** restores the mode to the stored factory defaults.
- **Switching a limit off** and applying it gives the laptop its own value back.
- **Turning tuning off** clears the saved user profiles and PROCHOT values, sets the CPU limits back to the stored factory limits, and resets the GPU clocks. The factory defaults are kept. Acer mode switching stays active.

Unset user tuning fields stay null in JSON. The editor shows the factory defaults as display fallbacks. Calibration does not fill the per-mode user profiles. Incomplete user profiles are skipped by automatic application. **Sync All Modes** uses the same settings for every mode.

Each mode also has CPU Boost, OS Power Mode and Smart Boost settings. CPU Boost and OS Power Mode are Windows settings and need no driver.

## Factory calibration

At startup, missing factory defaults are stored in `Tuning.FactoryDefaults` without a prompt. Existing complete defaults are kept. Enabling tuning also fills them in if they are still missing.

With the current driver the values are partly estimates:

- `FactoryStaticCpuPl1Watts` and `FactoryStaticCpuPl2Watts` are read from MSR `0x610`. If that fails, 65 W and 140 W are used.
- If those limits could be read, Balanced, Performance and Turbo use them. Otherwise these modes use built-in values from `CpuPowerLimitConfiguration`. Quiet and Eco always use built-in estimates.
- CPU Boost takes the mode Windows is using at that moment.
- The turbo time limit is read from the MSR, or set to 56 seconds.
- The PROCHOT offset, its lock state and Tj-Max are read from the CPU when possible and otherwise stay null.
- GPU limits are off.

Defaults captured by an older version through the ERM4 table or MCHBAR stay valid and are not replaced.

So **Reset** may not match your laptop's real stock limits.

If the driver can change the PROCHOT offset, it is not locked, and you have not set one, calibration stores the factory value as your setting and turns its switch on.

## Global PROCHOT offset

This section applies only to a driver that can change the offset. The current one cannot.

PROCHOT Offset sits under Enable Tuning as a global nullable value (0-63 °C below Tj-Max). A label row above the offset shows PROCHOT activation on the left and `Tj-Max` on the right (`Tj-Max − offset`). Its switch controls whether the offset is applied. Off leaves the hardware offset alone. On applies the global value (after CPU/GPU tuning when those are enabled, or on its own when both limit switches are off) and verifies readback. Apply uses the editor value; Save also persists `Tuning.ApplyProchotOffset` and `Tuning.ProchotOffsetCelsius`. The value is never stored in individual mode profiles.

The app checks programmable-offset support and BIOS locks, preserves unrelated temperature-target bits, and attempts to restore the original offset if write/readback fails. Calibration stores the readable factory offset once as `Tuning.FactoryProchotOffsetCelsius`.

## Application order

All manual, automatic, and session-restore operations share the mode-switch semaphore. CPU limits are written last, because a mode change in the EC can reload them.

CPU writes save the register's state first, check the value range and the lock bit, read the result back, and restore the old value if something does not match. If the BIOS has locked the limits, nothing is written and the app says so. A failed write is treated as possibly partial and is rolled back too. Startup restore reports partial failure rather than claiming full success.

## GPU tuning

These settings use the NVIDIA driver and need no ERM4 table. If the GPU is asleep, clock changes wait until it wakes up.

| Setting | Range | Interface |
| --- | --- | --- |
| Core Clock Offset | −200 to +250 MHz in 10 MHz steps | NVAPI `SetPerformanceStates20` (P0) |
| Memory Clock Offset | −500 to +1000 MHz in 50 MHz steps | NVAPI `SetPerformanceStates20` (P0) |
| Target Power Limit | 35 to 140 W in 5 W steps | NVML locked clocks |
| GPU Thermal Target | The range the driver reports | NVAPI |

**Target Power Limit** does not set a power limit. The app estimates a clock speed from the chosen wattage and caps the GPU clock there. Real power draw depends on the game and the GPU.

The clock offsets and the clock ceiling are reset when the app exits.

Delta (0–100 W), Dynamic Boost (0–25 W) and Platform Power Limit Offset (0–100 W) appear only when the stored factory defaults contain ERM4 GPU values. They cannot be written with the current driver.

## Audit references and limits

The MCHBAR notes in this section apply to code the current driver cannot reach. The package-limit register at MCHBAR + `0x59A0` is documented by [Intel's 13th-generation register reference](https://edc.intel.com/content/www/us/en/design/publications/13th-generation-core-processors-datasheet-volume-2-of-2/package-power-limit-package-rapl-limit-0-0-0-mchbar-pcu-offset-59a0/). Its lock makes the settings read-only; it does not prohibit reading them. The 7-bit time window follows `2^Y × (1 + F/4) × TimeUnit`, including encoded zero. Calibration decodes zero rather than substituting a 56-second default; the editor then rounds/snaps the captured seconds to its supported selections. The apply API's `tauEncoded == 0` convention (preserve the previous window) is separate from hardware decoding.

The audit used mocked writes and mode controls. It did not exercise live tuning or calibration. EC settling, Acer-specific profile bytes, static-floor policy, and behavior on additional SKUs still require physical-machine verification; Intel's register documentation alone does not establish those Acer policies.

## Calibration orchestration

Startup requests one capture when factory profiles or static CPU limits are incomplete. Concurrent callers share that operation. The mode-switch gate and busy state cover the complete capture; pending mode requests are cancelled before capture begins. The prior busy state and gate are restored on every exit.

A capture replaces the complete factory-profile set and its global metadata in one validated JSON update. It does not merge old optional readings: an unavailable PROCHOT offset, lock or TjMax remains null. Enabling tuning waits for any active capture.
