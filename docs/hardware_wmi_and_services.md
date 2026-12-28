# Acer WMI and OEM services

Modes, fans, sensors, battery, USB charging, and overdrive use `root\WMI`. Most lighting does not; see [Keyboard and cover lighting](keyboard_rgb_ec.md).

There is no AcerService TCP client in Nitro-Controller. On models with an Acer EC HID device, modes are set through that device first and through WMI if that fails.

---

## Classes

| Class | ACPI | Used for |
| :--- | :--- | :--- |
| `AcerGamingFunction` | `\_SB.WMID` / `WMBH` | Mode, fans, sensors, overdrive, BIOS GPU mux (reboot), boot sound |
| `BatteryControl` | `\_SB.AMW0` | 80% charge limit |
| `APGeAction` | `WMAA` | USB power-off charging, some LED timeout |

Namespace is always `root\WMI`.

---

## Power mode

```text
SetGamingMiscSetting( 0x0B | (mode << 8) )
GetGamingMiscSetting( 0x0B )  →  mode in bits 8..15
```

| Mode | Byte |
| :--- | :---: |
| Quiet | `0x00` |
| Balanced | `0x01` |
| Performance | `0x04` |
| Turbo | `0x05` |
| Eco | `0x06` |

After a successful set, Nitro-Controller applies a Windows overlay scheme:

| Modes | GUID |
| :--- | :--- |
| Quiet, Eco | `961cc777-2547-4f9d-8174-7d86181b8a7a` (Efficiency) |
| Balanced | all-zero (no overlay) |
| Performance, Turbo | `ded574b5-45a0-4f42-8737-46345c09c238` (Performance) |

Each mode's **OS Power Mode** setting can choose a different overlay. If the firmware does not support operating modes, Nitro-Controller changes the Windows power plan instead.

---

## Fans

`SetGamingFanBehavior`:

| UI | Payload |
| :--- | :--- |
| Auto | `0x410009` |
| Max | `0x820009` |
| Custom, both fans | `0xC30009` |
| CPU custom, GPU auto | `0x430009` |
| CPU auto, GPU custom | `0xC10009` |

Custom duty: `SetGamingFanSpeed` with

```text
gmInput = ((percent * 25600 / 100) & 0xFF00) + fanId
```

`fanId` 1 = CPU, 4 = GPU (2 on some models), 5 = second GPU fan where the firmware reports one. A second GPU fan adds its own bits to the behavior payload.

Identical custom PWM is not rewritten on a timer. Repeating the same duty made the EC restart the cycle and hiss. See [Custom fans](fan_control.md).

---

## Sensors (`GetGamingSysInfo`)

| Id | Reading |
| :---: | :--- |
| `0x01` | CPU °C |
| `0x02` | CPU fan RPM |
| `0x0A` | GPU °C (`0x09` or `0x0B` as a fallback) |
| `0x06` | GPU fan RPM |

---

## Battery charge limit

`BatteryControl.SetBatteryHealthControl`: status **1** = 80% cap, **0** = 100%. Preference stored as `Battery.ChargeLimitEnabled` in `nitro-controller.json`.

---

## GPU mux

Optimus / Automatic / Advanced Optimus use NVIDIA DDS only. **iGPU Only** disables the NVIDIA display adapter in Windows. Acer `SetGamingMiscSetting(((mode + 1) << 8) | 0x02)` stages the BIOS mux for **dGPU Only** and does not switch the live panel. See [GPU switching](gpu_switching_and_dds.md).

---

## Mode key

Chassis Mode/Turbo is not a WMI *set*. Nitro-Controller listens on:

1. `APGeEvent` / `AcerGenericEvent` (category `0x07`)
2. HID `ACPI\1025174B` / `HID\1025174B` report `04 85 FF` (non-keyboard collections)
3. Low-level keyboard hook scan `0x85` (and related chassis scans)

---

## OEM services Nitro-Controller can stop

**Settings → Advanced & Diagnostics → Acer Services** (visible with **Show Advanced Settings** on) stops and disables these services when they are installed:

- `AASSvc`, `ASMSvc`, `AICO_svc`, `AICO2_svc`
- `AcerCCAgentSvis`, `AcerDIAgentSvis`, `AcerQAAgentSvis`, `AcerAgentService`
- `AcerDeviceEnablingServiceV2`, `AcerServiceSvc`, `AcerCentralService`
- `AcerSysHardwareService`, `AcerHardwareService`, `AcerLightingService`
- `AcerCareCenterService`, `AcerQuickAccessService`, `AcerJumpstartService`
- `PredatorSenseService`, `NitroSenseService`, `PSSvc`, `NSSvc`

Nitro-Controller does not need them. Turning them off also closes leftover Acer/Predator Sense processes and disables the scheduled tasks that start Acer's own programs, so they cannot restart the services. Other tasks stay on, even if they have Acer in their name. Each service's earlier start setting is saved in `acer-services-backup.json` in the app's local data folder and used when you turn the services back on.

PredatorSense itself, if left running, will fight over mode and fans. Turn it off.

---
