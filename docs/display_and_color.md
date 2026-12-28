# Display refresh rate and color

---

## Refresh rate

Hybrid graphics expose the panel through a changing `\\.\DISPLAYn` name. Nitro-Controller finds the device with `DISPLAY_DEVICE_PRIMARY_DEVICE` and:

1. Enumerates modes with `EnumDisplaySettings`
2. Applies the matching width/height/frequency with `ChangeDisplaySettingsEx`, for the current session only

If you pick another attached monitor, its rate is set by device name and saved to the registry (`CDS_UPDATEREGISTRY`).

**Auto:** highest listed rate on AC, **60 Hz** on battery. It changes only the laptop's own panel and is skipped while an external monitor is the primary display. Manual: any rate the panel reported. Preference persisted as `Display.AutoRefreshRate` in `nitro-controller.json`.

---

## LCD Overdrive

The switch in **Settings → Hardware & Audio** uses Acer WMI: `GetGamingProfile` reports the state in byte 6 and `SetGamingProfile` changes it, followed by a readback. It is available only if the firmware reports a valid state, and applies to the built-in panel. Preference persisted as `Display.LcdOverdriveEnabled`.

---

## Brightness keys

Fn illumination keys move the **keyboard light**, not the LCD backlight, to the next step of 0/25/50/75/100%. They arrive as HID reports such as `04 7D FF` (down) and `04 7C FF` (up), keyboard scan codes, or WMI events.
