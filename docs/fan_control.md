# Custom fans

The Fans button in the main-window footer opens the fan editor. Eco, Quiet,
Balanced, Performance and Turbo each save one independent choice: Auto, Max or
Custom. Auto uses firmware policy; Max selects Acer's hardware Max mode; Custom
follows your own curve. The curve editor appears only for Custom, and switching
to Auto or Max keeps its saved points. New modes default to Auto.

**Save** stores your changes. **Apply** stores them and also switches to the mode
you are editing. **Test Curve** runs the edited curve for 10 seconds. Fan settings
follow performance-mode changes.

## Curves

Each mode has one CPU curve and one GPU curve. A curve is a list of points: a
temperature from 30 to 100 °C and a fan speed in RPM. Between points the target
follows a monotone cubic spline, so the speed never dips while the temperature
rises. Points are sorted when loaded, and a hotter point is never allowed to be
slower than a cooler one.

The two fans have separate targets. If the GPU temperature is unavailable, for
example because the GPU is asleep, the GPU fan has no target of its own. It joins
in about 200 RPM below the CPU fan once the CPU reaches 78 °C, and stops helping
at 72 °C.

In the editor, double-click the chart to add a point. Right-click a point, or
select it and press Delete, to remove it.

### Ready-made curves

The Fans window offers three curves: **Quiet**, **Balanced**, and **Cool**.
Speeds are shares of the fan's own (calibrated) top speed, and every curve
reaches full speed before the default hard override (93 °C CPU, 86 °C GPU).
Picking one only loads it into the editor. It takes effect with **Apply** or
**Test Curve**, and your 0 RPM and Direct-EC choices stay as they are.

### Starting curves

A mode without a saved curve starts from a built-in curve derived from decoded
Acer EC fan tables. There is a separate set for the Nitro AN515-58; Quiet and Eco
share one table. These are a starting point, not a copy of the firmware's
behavior. Firmware **Auto** remains the way to run Acer's own fan policy.

## Smoothing

| Setting | Default | Meaning |
| --- | --- | --- |
| Ramp up | 2 s | How fast the fan may speed up, 0–10 s. A short median filter removes single-sample temperature spikes; it is off when this is 0. |
| Ramp down | 4 s | How fast the fan may slow down, 0–10 s. From a high speed it falls faster, and gently near the end. |
| Cooldown dwell | 3 s | How long the temperature must stay lower before the fan slows down, 0–10 s. |
| Hysteresis | 2 °C | Temperature drop needed before the fan slows down, 0–5 °C. |
| Minimum speed (`MinRpmFloor`) | 1800 RPM | Lowest speed the curve asks for, 0–4000 RPM. By default the fan is handed back to firmware Auto below it. |

The controller reads the actual fan speeds and corrects the duty slowly until
the real speed matches the target. **Acoustic Fan Balancing** raises the slower
fan when the other one runs much faster, may slow the faster one a little, and
keeps them at least 200 RPM apart so that they do not hum against each other.

## 0 RPM and Direct-EC

Acer's own fan interface (WMI) accepts a duty percentage. On many models it
cannot go below what firmware Auto wants, so 0 RPM is allowed there only if
calibration showed that a zero command really stops the fans, and only below
55 °C CPU and 48 °C GPU.

**Direct EC Smooth Fan Control** drives the fans through the embedded controller
instead. It is offered only for the exact models and EC versions listed in
`CompalDirectEcFanController.Profiles`. The Nitro AN515-58 with EC 2.12 is
enabled directly; every other profile must first pass a self-test on your laptop.
It needs the bundled kernel driver, so Anti-Cheat Safe Mode turns it off.

With Direct-EC, 0 RPM must also be allowed for the mode. The fans may stop at
about 61 °C CPU and 54 °C GPU or below, and start again at 65 °C CPU or 58 °C GPU.

The GPU fan can stay off while only the CPU is warm. It starts when the GPU
reaches 58 °C or, because the heatpipes are shared, when the CPU reaches 78 °C.
It may stop again at 54 °C GPU and 72 °C CPU. A GPU that has just fallen asleep
counts as warm for another 30 seconds.

If the fans turn although the curve asks for 0 RPM, **Active Rule** in the Fans
window says why.

## Safety

The app checks temperatures while a Custom curve runs, and in Auto while Smart
Boost is on. Otherwise Acer's firmware alone is in charge in Auto and Max.

- **Hard override:** at 93 °C CPU or 86 °C GPU (adjustable, 75–100 and 68–95 °C)
  the delays and ramps are skipped, so the fan goes straight to its curve speed.
- **Emergency:** both fans go to full speed when the CPU reaches 95 °C or the GPU
  87 °C for three samples, or at once at 100 °C or 91 °C. It ends at 88 °C
  CPU and 80 °C GPU.
- **Stopped-fan guard:** if a fan reports 0 RPM for 4 seconds while the CPU is at
  72 °C or the GPU at 68 °C, Direct-EC control is released. At 85 °C or 80 °C
  this happens after 2 seconds and a 90% duty is written.
- **Lost sensor:** after three missing CPU temperature readings, the fans return
  to firmware Auto and the app shows a notice.
- **Failed write:** a rejected fan write is retried at once, then again after
  2 seconds. If that fails too, the app shows a notice and tries every 10 seconds. A speed that stays away from its target is
  also written again.
- **App stops responding:** while the app controls the fans, a separate
  `FanGuard` process returns them to Auto if the app's heartbeat is missing for
  5 seconds. Exiting the app returns them to Auto as well.

Identical targets are not rewritten on a timer. Writes pause while Dust Defender
runs. The Fans window warns when another monitoring tool may be using the EC.

## CoolBoost

CoolBoost is Acer's own setting that raises the highest fan speed the firmware
uses in Auto. The switch is in the Fans window. The choice is saved as
`Fans.CoolBoost`; as long as you have not made one, the app leaves the laptop's
own setting alone.

It is on only while the active mode uses Auto fans. The app switches it off for
Max, Custom and calibration, and checks it again after mode changes and sleep.
Every change is read back. When the app exits, your choice is applied again,
because the firmware then runs the fans in Auto. After a crash in Max or Custom
it stays off until the app runs again.

| Models | Switch |
|---|---|
| AN515-45, AN515-57 | Works if the firmware answers. Switching and reading back were confirmed on these models by other open-source projects, not yet with this app. |
| AN515-44, AN515-55, AN515-56, AN517-41, AN517-52, AN517-53, AN517-54 | Dimmed. Acer's manuals name CoolBoost, but the firmware call has not been confirmed. |
| All others | Dimmed. AN515-58 and PHN16-71 are known to refuse it. |

If you own a dimmed model that has CoolBoost in NitroSense, you can help without
changing anything through this app: save an **EC Probe** report from the Diagnostics
window with CoolBoost off in
NitroSense and another one with it on, and post both. The `CoolBoost` line should
change from `Raw=0x0` to `Raw=0x100`.

## Calibration

Calibration measures how fast your fans really turn at each duty. On hardware
listed for Direct-EC it runs the Direct-EC self-test first, and enables Direct-EC
for all modes if that passes. Otherwise it steps through 0–100% duty, then goes
back down at the low end to find the lowest speed that keeps the fans turning.
It stops if the CPU reaches 85 °C or the GPU 80 °C, and restores the previous
performance mode. Without calibration, RPM and duty are converted with the
model's default top speed.

## Telemetry

Custom mode and the fan editor request CPU and GPU temperatures and both fan
speeds. Before asking the NVIDIA driver, the sampler checks Windows' own device
power data and leaves a sleeping GPU alone. See [Telemetry](telemetry.md).

## Audio latency

Acer's WMI calls can run firmware code that briefly delays the whole system. The
app therefore skips unchanged targets and makes its hardware calls on a worker
thread. This reduces firmware calls; it does not prove the cause of any
particular audio problem. See Microsoft's
[audio latency explanation](https://microsoft.github.io/MIDI/kb/dpc-latency/).

## JSON storage

Fan curves are stored under `Fans.{Quiet|Eco|Balanced|Performance|Turbo}` in
`nitro-controller.json`:

- `ControlMode`: Auto (0), Max (1) or Custom (2).
- `Cpu` and `Gpu`: lists of `{ TempC, Rpm }` points.
- `RampUpSeconds`, `RampDownSeconds`, `CooldownDwellSeconds`,
  `HysteresisCelsius`, `IdleStopHysteresisCelsius`, `MinRpmFloor`.
- `UseDirectEcFanControl`, `AllowZeroRpmSilentIdle`, `UseEcAutoBelowMin`,
  `SafeQuietIdleBase`, `AcousticFanBalancing`.

`Stages` is the older format. It is still read and converted to `Cpu` and `Gpu`
points. The hard override temperatures, calibration results and the Direct-EC
self-test result are stored directly under `Fans`.
