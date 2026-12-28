<div align="center">

# Nitro-Controller

### Open-Source NitroSense & PredatorSense Alternative for Windows

[![Latest Release](https://img.shields.io/github/v/release/Baran-sys/Nitro-Controller?style=for-the-badge&color=00A8E8&label=Release)](https://github.com/Baran-sys/Nitro-Controller/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/Baran-sys/Nitro-Controller/total?style=for-the-badge&color=2EA043)](https://github.com/Baran-sys/Nitro-Controller/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D6?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/Baran-sys/Nitro-Controller/releases/latest)
[![License: MIT](https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge)](LICENSE)

**Nitro-Controller is a free Windows app that controls fans, performance modes, keyboard lighting, battery charging, and the GPU on Acer Nitro and Predator laptops. It is one lightweight program, with custom fan curves and 0 RPM silent fans on [supported models](#supported-hardware).**

[Download Latest Release](https://github.com/Baran-sys/Nitro-Controller/releases/latest) · [Features](#core-features) · [vs OEM Software](#why-nitro-controller) · [Installation](#installation) · [FAQ](#faq) · [Hotkeys & CLI](#hotkeys--cli) · [Build from Source](#building--testing-from-source)

<br/>

<img src="pics/Dashboard-v2.png" alt="Nitro-Controller Dashboard" width="460"/>

</div>

---

## Why Nitro-Controller?

| Feature | Acer NitroSense / PredatorSense | **Nitro-Controller** |
| :--- | :---: | :---: |
| **Background Services** | 4–6 heavy OEM services + webview bloat | **Single lightweight process** (on-demand helpers) |
| **Silent 0 RPM & Sub-2000 RPM Fans** | Locked to 2400–3000+ RPM minimums | **0 RPM idle & smooth Direct-EC PWM curves** ([supported ECs only](#supported-hardware)) |
| **Fan Curve Calibration** | Fixed coarse 10% gears | **Bi-directional RPM probing + cubic spline curves** |
| **Dynamic Thermal Guard** | None | **SmartBoost** (5s sustain, median filter, PROCHOT-aware) |
| **External PROCHOT / ThrottleStop** | Conflicts or ignored | **Automatically adapts thresholds (`< 90°C`)** |
| **Keyboard Off With Display** | Fixed 30s timeout only | **Zero-CPU `powrprof.dll` instant display-off sync** |
| **Windows 11 UI & OSDs** | Heavy Electron/UWP shell | **Native Acrylic/Mica/Aero Blur + WinUI 3-style OSD & Media Flyout** |
| **Feature Detection** | Often broken or hardcoded | **Dynamic hardware & audio capability probing** |
| **In-Game Telemetry HUD** | None | **DWM HUD without game injection (ETW FPS, 1% lows)** |
| **Open Source & Privacy** | Closed source, telemetry | **MIT License, zero telemetry, SHA-256 verified updates** |

---

## What's New in v3.7.2

> [!TIP]
> **Upgrading from PreySense?** Your settings (`preysense.json`), fan curves, startup task, and auto-updates carry over automatically.

- **Fan fixes (new in 3.7.2)**: fan control no longer stops after saving a curve, and the fan level stays steady at a steady temperature.
- **More translated texts, keyboard and screen reader support (new in 3.7.2)** in the app's windows.
- **Automation rules in the app (new in 3.7.2)**: change the mode, fans, refresh rate, or keyboard light by power source, external display, time, or running app. Switch on **Show Advanced Settings** to see them.
- **New commands (new in 3.7.2)**: `--safe-mode`, `--exit`, and `--status --json` for scripts.
- **New logo**, also in the title bar of every window.
- **Simpler settings**: search, and advanced settings that stay hidden until you switch on **Show Advanced Settings**.
- **Ready-made fan curves**: Quiet, Balanced, and Cool.
- **Mode/Turbo key actions**: max fans, microphone, overlay, keyboard light, show or hide the app, or open a program.
- **Keyboard light off on battery**, and highlights that follow the Windows accent color.
- **Fixes**: fans stuck after switching on Anti-Cheat Safe Mode, GPU fan curves on laptops whose firmware reports no GPU temperature, and a DTS crash that closed the app.

See the [release notes](https://github.com/Baran-sys/Nitro-Controller/releases/latest) for the full list.

---

## Core Features

### 1. Direct-EC Fan Engine, Calibration & Silent Idle
<p align="center">
  <img src="pics/Fan-Curve.png" alt="Nitro-Controller Fan Curves and Direct-EC Control" width="440"/>
</p>

- **Compal Direct-EC PWM Control**: Unlocks smooth N-step PWM fan control, sub-2000 RPM quiet profiles, and true **0 RPM Silent Idle** on supported Compal ENE 8051 Acer ECs (e.g., Nitro 5 AN515-58), protected by thermal fail-safes and an on-demand out-of-process `FanGuard` watchdog.
- **Bi-Directional Calibration & Cubic Splines**: Maps real physical RPM response from 0% to 100% duty (`FanCalibrationService`) and drives smooth, hunt-free curves via monotone cubic spline interpolation (`30°C–100°C`), ramp limiting, and PI anti-hunt tracking.
- **Acoustic Fan Balancing (Cross-Cooling)**: Speeds up the slower fan and eases off the louder one across the shared heatpipes: more airflow at about the same noise.

### 2. Universal Hardware Tuning & SmartBoost
<p align="center">
  <img src="pics/Power-Limits.png" alt="Nitro-Controller Tuning and Power Limits" width="440"/>
</p>

- **Intel Core & AMD Ryzen**: Supports Intel Core (10th–14th Gen, Core Ultra) and AMD Ryzen mobile CPUs for EC modes, fan curves, and boost policies. CPU power readings need an Intel CPU.
- **PawnIO Driver (optional)**: One-click installer for the official Microsoft-signed **PawnIO** driver enabling Intel PL1/PL2 power limits (`MSR 0x610`) and CPU power, voltage, and clock readings. The PROCHOT offset can be read but not changed. CPU power limits are not available on AMD. Without PawnIO, CPU clocks come from Windows (`CallNtPowerInformation`). Some anti-cheats block it; see [Anti-Cheat](#anti-cheat).
- **GPU MUX & Lazy NVAPI Tuning**: Full **Auto (DDS)**, **Hybrid (Optimus)**, **Advanced Optimus**, **dGPU Only** (with black-screen safety guard), and **iGPU Only** support. Core/VRAM clock offsets, a GPU thermal target, and NVML frequency ceilings. Clock changes wait instead of waking a sleeping discrete GPU from D3cold.

### 3. RGB Keyboard & Display-Synced Lighting
<p align="center">
  <img src="pics/Lighting.png" alt="Nitro-Controller RGB Keyboard Lighting" width="440"/>
</p>

- Multi-zone RGB customization across Acer EC, HID, and OEM USB transports: Static, Breathing, Wave, Zoom, Neon, direction control, software effects such as Screen Ambient, and per-mode colors.
- **Turn Off With Display**: Instant zero-CPU backlight off on display sleep, full restore on wake.
- Lid logo and chassis light bar controls on supported Predator laptops.

### 4. Platform Power, DTS:X Ultra & System Tools
<p align="center">
  <img src="pics/Platform-Settings.png" alt="Nitro-Controller Platform Settings" width="440"/>
</p>

- **DTS:X Ultra & TrueHarmony Audio**: Automatic detection and preset switching (including endpoint `APO4-*` profiles).
- **Battery Health Limiter**: Hardware 80% charge cap on AC plus **One-Time 100% Charge** for travel (auto-reverts to 80% when full or unplugged).
- **Auto Refresh Rate & LCD Overdrive**: Drops panel refresh rate to 60 Hz on battery, restores the highest rate on AC; toggles LCD Overdrive on supported panels.
- **Acer OEM Debloater**: Disables heavy OEM services (such as `AcerCareCenterService`, `PredatorSenseService`, `AcerAgentService`) and can turn them back on.
- **Per-Game Profiles**: Finds installed Steam, Epic, GOG, and Xbox games. Each game can have its own performance mode, fan mode, CPU and GPU settings, and keyboard light off, applied while it runs.

### 5. HUD Overlay & Telemetry
<p align="center">
  <img src="pics/Overlay.png" alt="Nitro-Controller In-Game HUD Overlay" width="420"/>
  <img src="pics/Metrics.png" alt="Nitro-Controller Overlay Configuration" width="420"/>
</p>

- Borderless Win32/DWM layered HUD — **no DLL injection, no Direct3D hooking**.
- Live CPU/GPU temps, clocks, fan RPM, wattage, VRAM, ETW FPS, and **1% lows**, with optional graphs for the sensor readings.

---

## Supported Hardware

| Series | Recognized Models |
| :--- | :--- |
| **Acer Nitro** | Nitro 5 (`AN515`, `AN517`), Nitro 16 (`AN16`), Nitro 17 (`AN17`), Nitro V 15 (`ANV15`), Nitro V 16 (`ANV16`, `ANV16S`), Nitro Lite (`NL16`) |
| **Acer Predator** | Predator Helios (`PH315`, `PH317`, `PH717`, `PH16`, `PH18`, `PHN16`, `PHN16S`) |
| **CPUs** | Intel Core 10th–14th Gen & Core Ultra · AMD Ryzen Mobile |
| **GPUs** | NVIDIA GeForce GTX / RTX Laptop GPUs + Intel / AMD iGPUs |
| **Languages** | English (`en-US`), Türkçe (`tr-TR`), 简体中文 (`zh-CN`), हिन्दी (`hi-IN`), Español (`es-ES`), Français (`fr-FR`) |

"Recognized" means the app knows the model and probes what its firmware offers. It does not mean every feature was tested on it:

| Level | Models |
| :--- | :--- |
| **Tested on real hardware, including 0 RPM fans** | Nitro 5 `AN515-58` (board `Jimny_ADH`, EC 2.12) |
| **0 RPM candidate, not yet tested by us; stays off until it passes a self-test on your laptop** | `AN515-45`, `AN515-55`, `AN515-57`, `AN515-58` (EC 2.10, 2.14), `AN517-54`, `AN517-55`, `AN16-51`, `ANV16-41`, `ANV16-71`, `PH315-55`, `PH317-56`, `PHN16-71`, `PHN16-72` (specific EC versions only) |
| **Recognized; fans use Acer's own firmware interface, so no 0 RPM** | All other models above |

Tried it on another model? Please [open an issue](https://github.com/Baran-sys/Nitro-Controller/issues) with your model, BIOS version, and what works.

### Anti-Cheat

- The HUD does not inject into or hook games.
- Direct-EC fan control and power limits use **kernel drivers**, and an anti-cheat may block those or refuse to start a game. FACEIT is known to block PawnIO.
- **Settings → Advanced & Diagnostics → Anti-Cheat Safe Mode** unloads these drivers. Direct-EC fan curves, 0 RPM, and driver-based power limits are unavailable while it is on.
- No tool can promise it will never be flagged. Turn Safe Mode on before playing protected games.

---

## Installation

1. Download the latest release from [**GitHub Releases**](https://github.com/Baran-sys/Nitro-Controller/releases/latest):
   - **`NitroController.exe`** *(Recommended)* — Self-contained single-file executable, no .NET runtime required.
   - **`NitroController-FrameworkDependent.exe`** — Lightweight build for systems with [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) installed.
2. Run as **Administrator** (required for WMI/EC hardware access).
3. *(Optional)* Accept the one-click **PawnIO** prompt to unlock power limits (PL1/PL2) on Intel CPUs.
4. *(Recommended)* In **Settings**, turn on **Show Advanced Settings**, then turn off **Acer Services** under **Advanced & Diagnostics** to disable redundant Acer background services.

---

## FAQ

### Is there an open-source alternative to NitroSense or PredatorSense on Windows?
Yes. Nitro-Controller covers performance modes, fan control, keyboard lighting, the battery charge limit, and GPU modes, depending on what your laptop's firmware offers.

### Can I set a custom fan curve on an Acer Nitro 5?
Yes. Each performance mode has its own CPU and GPU fan curve. It is tested on the Nitro 5 `AN515-58`. Other models are listed under [Supported Hardware](#supported-hardware).

### Can the fans stop completely (0 RPM)?
On supported embedded controllers, yes. It is confirmed on the `AN515-58` (EC 2.12). On other candidate models it stays off until your laptop passes a self-test, and the remaining models use Acer's own fan interface, which has no 0 RPM.

### Can I limit battery charging to 80%?
Yes, if your laptop's firmware supports it. There is also a one-time 100% charge for travel. Acer's firmware offers only 80% or 100%, nothing in between.

### Is it safe with anti-cheat?
No tool can promise that. Turn on **Anti-Cheat Safe Mode** before playing protected games. See [Anti-Cheat](#anti-cheat).

### Does it work on Linux?
No, it runs on Windows 10 and 11 (x64) only.

### Is this an official Acer app?
No. It is an independent project, not affiliated with Acer. Acer, Nitro, Predator, NitroSense, and PredatorSense are trademarks of Acer.

---

## Hotkeys & CLI

| Shortcut / Command | Action |
| :--- | :--- |
| **Nitro / Predator Key** or `Ctrl+Alt+P` | Show / hide Nitro-Controller |
| **Nitro / Predator + `1`–`5`** | Switch performance mode (Eco / Quiet / Balanced / Performance / Turbo) |
| **Nitro / Predator + `R`** | Toggle in-game HUD overlay |
| `Ctrl+Shift+F5` | Switch to the next performance mode |
| `NitroController.exe --mode <quiet\|balanced\|performance\|turbo\|eco>` | Switch mode (works with or without the app running) |
| `NitroController.exe --fan <auto\|max\|custom>` | Switch fan mode (`custom` needs the app running) |
| `NitroController.exe --battery-limit <80\|100>` | Set battery charge cap (works with or without the app running) |
| `NitroController.exe --rgb <on\|off>` / `--brightness <0..100>` | Keyboard light on/off or brightness (needs the app running) |
| `NitroController.exe --safe-mode <on\|off>` | Switch Anti-Cheat Safe Mode (needs the app running) |
| `NitroController.exe --status` / `--status --json` | Show the mode, fans, and temperatures (needs the app running) / the same as one line of JSON for scripts |
| `NitroController.exe --exit` | Close the running app and return the fans to the firmware |
| `NitroController.exe --help` | List the options |
| `NitroController.exe --minimized` / `--apply-lighting` | Start in tray / apply saved RGB |

Options can be combined. The exit code is 0 on success, 1 if a command failed, and 2 if the app had to be running but was not reachable.

---

## Architecture

Built with **.NET 10** and **C# 14**:
- **`NitroController.Core`** — Hardware abstraction layer, Acer WMI & Compal Direct-EC PWM controllers, NVML/NVAPI GPU control, PawnIO CPU telemetry, SmartBoost engine, `DisplayPowerWatcher`, `FanGuardHost`, fan calibration, and cubic spline solvers.
- **`NitroController.Frontend`** — Modern WPF UI (CommunityToolkit MVVM), Windows 11 DWM Acrylic/Mica/Aero blur & solid fallback, native OSD toasts & SMTC Media Flyout, and 6-language localization.
- **`NitroController.Overlay`** — Injection-free Win32/DWM borderless HUD with ETW FPS and sensor graphs.
- **`NitroController.Tests`** — Automated MSTest tests covering thermal/fan/SmartBoost safety bounds, Direct-EC/WMI protocols, GPU MUX, config serialization, localization completeness, and release packaging.

---

## Building & Testing from Source

Requires the **.NET 10 SDK** on Windows 10/11 x64:

```powershell
# Build self-contained single-file executable (outputs to dist\NitroController.exe)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\publish.ps1

# Run the full automated test suite
dotnet test NitroController.slnx -c Release
```

---

## License & Credits

Licensed under the **MIT License** — see [LICENSE](LICENSE).  
Nitro-Controller started as a fork of [PreySense](https://github.com/hammadzaigham/PreySense) by Hammad Ahmed and is now developed separately.

Built with gratitude to the Acer hardware reverse-engineering community, LibreHardwareMonitor, PawnIO, and NVAPI contributors.
