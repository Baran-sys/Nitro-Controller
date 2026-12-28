# Keyboard and cover lighting

Nitro-Controller looks for lighting devices at startup and lists the ones it finds. If it finds none, it looks again when a HID device arrives. A device that stops answering, for example after sleep, is opened again. OpenRGB and Acer Lighting TCP are not used.

| Path | Code | Used for |
| :--- | :--- | :--- |
| ENEK5130 HID | `EnekRgbClient` | 4-zone keyboard and cover logo, described below |
| Acer HID (KYD) | `AcerHidLightingDevice` | Other targets the same kind of controller reports, such as the Mode key or light bars, and keyboards |
| OEM USB keyboard | `OemUsbLightingDevice` | Keyboards with individually addressable keys |
| Acer EC through WMI | `AcerEcLightingDevice` | EC-driven lights, only if the firmware confirms them |
| Acer lighting service | `AcerLightingPipeClient` | Devices offered by `AcerLightingService` over a named pipe, only if that service is already running. Nitro-Controller never starts it. |

The rest of this page describes the ENEK5130 path.

---

## Applying changes

The editor captures lighting values on the UI dispatcher. HID writes, effect transitions and JSON saves run on one background worker. Rapid edits replace the pending snapshot while preserving whether keyboard or cover changes still need applying; they do not queue a long series of obsolete writes. Cover updates for software effects use the same worker and do not save the JSON. Hardware errors go to `debug.log`.

Static colors and their final brightness are applied together. Equal RGB values in all four zones use one all-zones HID report; mixed colors retain individual zone reports. A software animation stops after an unexpected frame error rather than retrying it every 100 ms.

Shutdown drains the final lighting save and waits for active writes before closing the device. This wait is limited to shutdown; interactive handlers do not wait synchronously for the hardware.

## Device

| | |
| :--- | :--- |
| Hardware | `HID\ENEK5130` (also seen as `VID_048D&PID_C985`) |
| Report | Feature report **`0xA4`**, **11 bytes** |
| Keyboard target | `0x21` |
| Cover logo target | `0x83` |
| Zone masks | `0x01`, `0x02`, `0x04`, `0x08` (all zones `0x0F`) |

`USB\VID_1025&PID_174B` report `0xA0` is the generic Acer EC channel. Nitro-Controller does **not** send RGB on `0xA0`.

Client: `NitroController.Core/Hardware/EnekRgbClient.cs`. `AcerCoverLogoHidClient` is a thin wrapper around `SetLogoLighting`.

### Keyboard packet

| Byte | Field |
| :---: | :--- |
| 0 | Report ID `0xA4` |
| 1 | Target `0x21` |
| 2 | Effect opcode |
| 3 | Brightness 0–100 |
| 4 | Speed |
| 5 | Direction |
| 6–8 | R, G, B |
| 9 | Zone mask |
| 10 | `0x00` |

Identical zone colors are sent once with mask `0x0F`. Mixed colors are four reports.

### Cover logo packet

Same layout with target `0x83`. Logo effect opcodes: static `0x02`, breathing `0x04`, neon `0x05`. Off is brightness 0 / mode 0.

---

## Hardware keyboard effects

Run on the controller. Nitro-Controller sends one report and stops.

| UI index | Name | Opcode |
| :---: | :--- | :---: |
| 0 | Static (4-zone) | `0x02` |
| 1 | Breathing | `0x04` |
| 2 | Neon Wave | `0x05` |
| 3 | Color Wave | `0x07` |
| 4 | Ripple (Shifting) | `0x08` |
| 5 | Zoom | `0x09` |
| 6 | Snake / Meteor | `0x0A` |
| 7 | Disco / Twinkling | `0x0B` |

The EC does not expose live per-zone color while Wave, Ripple, Zoom, Snake, or Disco are running.

---

## Software animations

`CustomLightingEffectsEngine` (~35 fps) paints four `Color`s and calls `SetZoneColors`. Live effects: Rainbow Cycle, Police Strobe, Fire Ember, Matrix Cascade, Cylon Scanner, Aurora Drift, Heartbeat, Lightning Storm, Starlight, Neon Pulse, Plasma Orb, Glitch Storm, Bio Hazard, Solar Flare, Screen Ambient, Ambient + Beat, Reactive Typing. Retired enum slots (CPU Heatmap, Battery Fuel Gauge, Ocean Tide, Ice Crystal) remain for stable indexes but are not offered in the UI.

Idle timeout: if keyboard backlight timeout is > 0, the engine stops HID writes after that many seconds without input so the EC idle timer can actually expire (continuous HID frames would keep the backlight awake). A frame that has not changed is sent once per second.

---

## Cover logo modes

The lid LED only implements Off, Static, Breathing, Neon. It cannot play Wave or the software animations.

**Mode** is a fifth choice, for the logo and the keyboard: a static color that follows the performance mode. Defaults are Eco `#10FF10`, Quiet `#A0FF90`, Balanced `#00AEC7`, Performance `#2E09D0`, Turbo `#C700FF`. Each color can be changed.

---

## Sync With Keyboard

`IsCoverSyncWithKeyboard`:

| Keyboard effect | Logo |
| :--- | :--- |
| Static | Average of the four zone colors, logo static |
| Breathing | Selected keyboard color, logo breathing |
| Neon and other hardware effects | Logo neon |
| All software effects | Logo neon |

Average source:

- Software engine running → last 4-zone frame
- Otherwise pending zone preset or stored zone hex colors

During software animations the logo runs its own neon effect. It is updated only when the animation starts and when the keyboard goes idle or wakes up, not on every frame.

Brightness and speed follow the keyboard sliders while sync is on.

---

## Timeout and power

Keyboard backlight timeout is written through Acer APGe WMI (`SetLedTimeoutSeconds`). A separate, shorter or longer timeout can be used on battery. Cover power is logo mode 0.

**Turn Off With Display** switches the keyboard light off when Windows turns the display off and restores it afterwards. The light can also be kept off on battery; pressing the brightness-up key turns it back on until the next power change.

If `EnekRgbClient.IsAvailable` is false, calls on this path do nothing.
