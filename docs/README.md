# Nitro-Controller technical documentation

Product overview: [root README](../README.md).

| Document | Contents |
|---|---|
| [Driver tuning](driver_tuning.md) | PawnIO and NVIDIA tuning, factory defaults, Apply/Save/Reset |
| [Configuration](configuration_json.md) | `nitro-controller.json` layout and persistence |
| [Telemetry](telemetry.md) | Overlay sampling, clocks, graphs, missing values |
| [Fans](fan_control.md) | Per-mode Auto / Max / Custom curves |
| [GPU switching](gpu_switching_and_dds.md) | NVIDIA Advanced Optimus, iGPU Only and Acer BIOS mux |
| [WMI and services](hardware_wmi_and_services.md) | OEM mode, fan, battery, charging, services |
| [Keyboard and logo RGB](keyboard_rgb_ec.md) | Lighting devices and software effects |
| [Display and color](display_and_color.md) | Refresh rate, auto-on-battery, LCD Overdrive |
| [AN515-58 EC research](ec-an515-58-research.md) | Fan registers and findings on the Nitro AN515-58 |
| [Release notes](releases/) | v3.0.0 to v3.0.6; newer notes are on GitHub Releases |

Stand-alone helper scripts live in [`scripts/`](scripts/). The app does not use them.
