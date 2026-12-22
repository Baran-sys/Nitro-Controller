# PreySense-Nitro (Nitro-Controller)

**Nitro-Controller** (repository: `PreySense-Nitro`) is a lightweight, open-source hardware control, thermal tuning, RGB lighting, and telemetry suite built specifically for **Acer Nitro** and **Acer Predator** gaming laptops. It completely replaces heavy OEM software (NitroSense / PredatorSense) with a native Windows 11 Fluent interface, Direct-EC silent fan control, intelligent thermal protection, zero-bloat background efficiency, and universal Intel Core & AMD Ryzen support.

Verified across Acer Nitro (`AN515`, `AN16`, `AN17`, `ANV15`, `ANV16-41`) and Acer Predator Helios (`PH16`, `PH18`, `PHN16`, `PHN16S`).

<p align="center">
  <img src="pics/Dashboard-v2.png" alt="Nitro-Controller Dashboard" width="450">
</p>

---

## What's New in v3.6.0

- **Rebranded to Nitro-Controller**: Unified in-app branding across all windows, tray menus, dialogs, and localization while preserving full backward compatibility with existing configs, tasks, and auto-updates.
- **SmartBoost v3.6 Thermal Guard**: Completely overhauled dynamic CPU boost & thermal protection with a **5-second sustain window** (anti-spike), **3-sample median temperature filter**, **external PROCHOT (`< 90°C` / ThrottleStop) awareness**, **power-mode-scaled fan floor** (no more 4500 RPM blasts in Quiet mode), **jitter-tolerant fast recovery**, and guaranteed boost-mode restoration.
- **Zero-CPU "Turn Off With Display" Keyboard Lighting**: Event-driven `powrprof.dll` (`GUID_CONSOLE_DISPLAY_STATE`) watcher turns off keyboard RGB/backlight the instant your screen turns off and restores your exact saved brightness & effects when it wakes — with **0% CPU polling**.
- **Native Windows 11 Blur & Solid WinUI 3 OSD Suite**:
  - Toggleable **Blur** (`Acrylic`, `Mica`, `Mica Alt`, `Aero Blur`) with a clean, fixed 5% smoked-glass tint — and automatic crisp **WinUI 3 solid surfaces** for toasts and flyouts when Blur is off.
  - Top-left **Media Player Flyout** (SMTC integration for Spotify, browsers, etc.) with optional auto-show on track change, plus native **Mode Switch**, **Lock-Key**, and **Brightness** OSD toasts.
- **Dynamic Hardware Feature Detection & DTS:X Ultra**: Zero hardcoded capabilities — automatically probes LCD Overdrive, attached monitors, **DTS:X Ultra / TrueHarmony** (including dynamic endpoint `APO4-*` presets), BIOS Boot Sound, USB Power-Off Charging, and NVIDIA DDS/MUX support at runtime.
- **Ultra-Low Background RAM & CPU Footprint**: On-demand `FanGuard` watchdog (runs only when Direct-EC manual override is active), sleeping SMTC media watcher when disabled, automatic 45s/60s idle release for popups and hidden tool windows, plus passive boot GPU/MUX discovery recovery and EC fan cache invalidation after firmware mode switches.

---

## Key Features

### Direct-EC Smooth Fan Control, Calibration & Silent Idle
- **Compal Direct-EC PWM Control**: Bypasses coarse WMI 10% gears and the 3000 RPM kick-zone on supported Compal ENE 8051 Acer ECs (e.g. Nitro 5 AN515-58), unlocking smooth N-step PWM curves, **sub-2000 RPM quiet operation**, and true **0 RPM Silent Idle** with thermal fail-safes and an on-demand out-of-process `FanGuard` watchdog.
- **Bi-Directional Fan Calibration & Monotone Cubic Splines**: Automated RPM-to-duty probing (`FanCalibrationService`) paired with oscillation-free monotone cubic spline curves (30°C–100°C), slew-rate limiting, and PI anti-hunt tracking.
- **Acoustic Fan Balancing (Cross-Cooling)**: Asymmetrically assists cooling across shared heatpipes with a 200 RPM anti-beat offset for quieter acoustics.
- **Automatic EC Latch & Firmware Cache Sync**: Cleanly releases EC overrides (`SetFanBehavior(0)`) and invalidates cached fan state whenever EC reloads ROM tables after a performance mode switch.

### Universal Hardware Tuning & SmartBoost Thermal Guard
<p align="center">
  <img src="pics/Power-Limits.png" alt="Nitro-Controller GPU and Power Limit Tuning" width="450">
</p>

- **Intel Core & AMD Ryzen Support**: Full WMI/EC telemetry, performance modes, fan curves, and CPU boost policies across Intel Core (10th–14th Gen, Core Ultra) and AMD Ryzen mobile CPUs.
- **PawnIO Driver Integration**: Uses the official Microsoft-signed, anti-cheat-safe **PawnIO** driver (with one-click installer prompt) for Intel MSR / MCHBAR PL1/PL2 power limits, **PROCHOT Offset (`MSR 0x1A2`)**, AMD SMU power limits where supported, and native Windows `CallNtPowerInformation` fallback.
- **SmartBoost Thermal Guard**: Monitors filtered CPU temperature and steps down turbo boost only after sustained thermal pressure near your active thermal/PROCHOT limit, scaling cooling politely by power mode (Quiet / Balanced / Performance / Turbo) and cleanly restoring your boost mode once cooled.

### Advanced GPU MUX, Lazy NVAPI Clocks & Per-Game Profiles
- **Complete Display MUX Suite**: Supports **Auto (NVIDIA DDS)**, **Hybrid (Optimus)**, **Advanced Optimus**, **dGPU Only** (with hardware capability guard against black-screen boots), and **iGPU Only** — plus automatic passive boot recovery if GPU/MUX state settles late after startup.
- **Lazy NVAPI Clock & Memory Offsets**: Applies core/VRAM offsets and NVML frequency ceilings on demand without waking the discrete GPU from D3cold sleep.
- **Per-Game Tuning (`GameLaunchWatcher`)**: Auto-scans Steam, Epic Games, GOG, and Xbox games; automatically switches performance mode, CPU boost, GPU limits, fan profile, Win-Key Lock, and keyboard lighting on launch and restores everything on exit.

### RGB Keyboard & Lighting Control
<p align="center">
  <img src="pics/Lighting.png" alt="Nitro-Controller RGB Keyboard Lighting" width="450">
</p>

- Multi-zone RGB keyboard customization across Acer EC, HID, and OEM USB transports with Static, Breathing, Wave, Zoom, Neon, and per-mode color profiles.
- **Turn Off With Display**: Instantly turns off keyboard lighting when the display sleeps and restores it on wake with zero CPU usage.
- Lid logo & chassis light bar controls on supported Predator models.

### Platform Power, Audio & System Maintenance
<p align="center">
  <img src="pics/Platform-Settings.png" alt="Nitro-Controller Platform Settings" width="450">
</p>

- **DTS:X Ultra & TrueHarmony Audio**: Dynamic preset discovery and switching (including `APO4-*` endpoint presets) when supported by your audio stack.
- **Battery Health Limiter & One-Time 100% Charge**: Hardware 80% charge cap on AC with a one-click travel override that automatically re-enables 80% once full or unplugged.
- **Auto Display Refresh Rate & LCD Overdrive**: Drops panel refresh rate to 60 Hz on battery and restores high refresh rates on AC; toggles LCD Overdrive on supported panels.
- **Acer OEM Services Debloater**: Disables heavy OEM background services (`AcerCareCenter`, `PredatorSenseService`, `AcerAgent`) to reclaim RAM and CPU.
- **USB Power-Off Charging, Boot Sound & JSON Backup**: Dynamic capability detection plus one-click settings & sanitized diagnostic bundle export.

### Anti-Cheat-Safe In-Game HUD Overlay & OSD
<p align="center">
  <img src="pics/Overlay.png" alt="Nitro-Controller In-Game Overlay" width="450">
</p>
<p align="center">
  <img src="pics/Metrics.png" alt="Nitro-Controller Telemetry Metrics" width="450">
</p>

- Lightweight Win32 / DWM layered borderless HUD (no DLL injection or Direct3D hooking — 100% anti-cheat safe).
- Real-time CPU/GPU temperatures, clocks, fan RPM, wattage, VRAM, ETW FPS, **1% / 0.1% lows**, and frametime graph.
- **Hotkeys & Headless CLI**:
  - **Nitro / Predator Key** or global `Ctrl+Alt+P`: Show / hide Nitro-Controller.
  - **Nitro/Predator + `1`–`5`**: Switch performance modes.
  - **Nitro/Predator + `R`**: Toggle HUD overlay.
  - **CLI**: `PreySense.exe --mode <quiet|balanced|performance|turbo|eco>`, `--fan <auto|max>`, `--battery-limit <80|100>`, `--minimized`, `--apply-lighting`.

### Multi-Language Support
Full UI and tooltip localization in 6 languages: **English (`en-US`)**, **Türkçe (`tr-TR`)**, **简体中文 (`zh-CN`)**, **हिन्दी (`hi-IN`)**, **Español (`es-ES`)**, and **Français (`fr-FR`)**.

---

## Architecture

Built on **.NET 10** and **C# 13**:
- **`PreySense.Core`**: Hardware abstraction layer, Acer WMI & Compal Direct-EC controllers, NVML/NVAPI GPU control, PawnIO MSR/SMU telemetry, SmartBoost engine, `DisplayPowerWatcher`, `FanGuardWatchdog`, fan calibration, and monotone cubic solvers.
- **`PreySense.Frontend`**: Modern WPF UI with CommunityToolkit MVVM, Windows 11 DWM Acrylic/Mica/Aero blur & WinUI 3 solid fallback, native OSD toasts & SMTC media flyout, and 6-language localization.
- **`PreySense.Overlay`**: Lightweight Win32/DWM layered borderless HUD with ETW FPS and frametime graph.
- **`PreySense.Tests`**: Automated MSTest suite covering thermal/fan/SmartBoost safety bounds, WMI/Direct-EC protocols, GPU MUX, config serialization, localization completeness, and release packaging.

---

## Requirements

- Windows 10 (21H2+) or Windows 11 (22H2+ recommended for Acrylic/Mica blur) 64-bit.
- Acer Nitro or Acer Predator laptop.
- Administrator privileges (required for WMI/EC hardware access).
- Zero external runtime dependencies (distributed as a self-contained single-file executable, plus a lightweight framework-dependent build).

---

## Building & Testing from Source

Install the **.NET 10 SDK**, then run:

```powershell
# Build self-contained single-file executable (outputs to dist\PreySense.exe)
powershell -NoProfile -ExecutionPolicy Bypass -File .github\publish.ps1

# Run the full automated test suite
dotnet test PreySense.Tests\PreySense.Tests.csproj -c Release
```

---

## Attribution & License

`PreySense-Nitro (Nitro-Controller)` originated from community Acer Predator/Nitro WMI & EC tooling and has been extensively rewritten into a modern .NET 10 architecture. Licensed under the **MIT License** — see [LICENSE](LICENSE).
