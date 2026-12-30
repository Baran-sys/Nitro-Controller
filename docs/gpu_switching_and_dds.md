# GPU display switching

The main window uses NVIDIA Dynamic Display Switching (DDS), Windows device control for iGPU Only, and the Acer firmware mux for dGPU Only (reboot). Acer WMI does not switch the live panel.

---

## Main-window modes

| UI | Code | Who drives the panel | Reboot |
| :--- | :---: | :--- | :---: |
| Auto | 1 | Driver switches on 3D load | No |
| iGPU Only | – | iGPU; the NVIDIA display adapter is disabled in Windows | No |
| Hybrid | 0 | iGPU; dGPU may RTD3 | No |
| Advanced Optimus | 2 | NVIDIA dGPU via DDS | No |
| dGPU Only | BIOS | Firmware mux; iGPU absent after POST | Yes |

The window always shows every mode. A mode the laptop does not have, or that is not confirmed yet, is dimmed and cannot be clicked; its tooltip says why. The app remembers the NVIDIA driver's answer about Advanced Optimus until the BIOS, the GPU, or the driver changes. dGPU Only is dimmed and blocked on models known to have no mux (`AcerModel.IsKnownNoMuxModel`), and refused if the firmware mux state cannot be read. While dGPU Only is active, the other modes return after switching back, which also needs a restart.

## NVIDIA DDS (`nvcpl.dll`)

Nitro-Controller calls `NvCplApiInit` / `GetInfo` / `GetSetting` / `SetSetting` / `Execute` from the NVIDIA Control Panel library.

| Id | Use |
| :--- | :--- |
| `0x17` | DDS capability / status bitmask |
| `0x332` | Display mode: 0 Optimus, 1 Automatic, 2 dGPU |
| `0x333` | Whether an app is blocking a switch |
| `0x10000` | Commit staged settings |

Typical switch is a few seconds. Fullscreen exclusive apps can block it; Nitro-Controller can list NVML compute/graphics clients so those processes can be closed.

## Acer BIOS mux (dGPU Only)

Used only by **dGPU Only**:

```text
SetGamingMiscSetting( ((predatorMode + 1) << 8) | 0x02 )
  → ACPI WMBH → SMI 0xD0 → NVRAM display-mode byte
  → shutdown /r /t 0, after you confirm
```

Predator Sense `GPU_MODE` is 0 Optimus, 1 NVIDIA GPU only, 2 Automatic. Nitro-Controller stores Automatic as 1 and Discrete as 2, so those two are swapped before the call. NVIDIA GPU only is `0x202`. Firmware byte 1 / 2 / 3 is Optimus / NVIDIA GPU only / Automatic. After reboot, Nitro-Controller treats BIOS dGPU-only as active when an Intel/AMD iGPU is missing and NVIDIA is present.

Insyde Setup NVRAM offset for this display-mode byte on PHN16 / PHN16S-class firmware is `0x50`.
