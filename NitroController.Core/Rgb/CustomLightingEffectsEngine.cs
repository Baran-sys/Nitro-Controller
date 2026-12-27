using System;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using NitroController.Helpers;

namespace NitroController.Rgb
{
    public enum CustomEffectMode
    {
        None = 0,
        RainbowCycle = 8,
        // Retired. Values stay so saved mode indexes do not shift.
        CpuHeatmap = 9,
        BatteryFuelGauge = 10,
        PoliceStrobe = 11,
        FireEmber = 12,
        MatrixCascade = 13,
        CylonScanner = 14,
        AuroraDrift = 15,
        // Retired. Values stay so saved mode indexes do not shift.
        OceanTide = 16,
        Heartbeat = 17,
        LightningStorm = 18,
        Starlight = 19,
        // Retired. Values stay so saved mode indexes do not shift.
        IceCrystal = 20,
        NeonPulse = 21,
        PlasmaOrb = 22,
        GlitchStorm = 23,
        BioHazard = 24,
        SolarFlare = 25,
        ScreenAmbient = 26,
        AmbientBeat = 27,
        ReactiveTyping = 28
    }

    /// <summary>What the effects engine needs from the hardware layer.</summary>
    internal interface ILightingFrameSink
    {
        Color[] ZoneColors { get; }
        bool IsEnekRgbAvailable { get; }
        /// <param name="animationFrame">
        /// True for ordinary animation frames, which may skip firmware state that has not changed.
        /// </param>
        void SetZoneColors(Color[] colors, byte brightness, bool animationFrame);
        void SetLedTimeoutSeconds(int seconds);
    }

    /// <summary>
    /// Real-time custom software lighting and interactive effects engine.
    /// Drives dynamic, reactive 4-zone lighting across the physical ENEK5130 keyboard
    /// and GUI visualizers with low latency and zero external service dependencies.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public sealed class CustomLightingEffectsEngine : IDisposable
    {
        private readonly ILightingFrameSink _wmi;
        private readonly Func<IAmbientZoneSource> _createAmbientSource;
        private CancellationTokenSource? _cts;
        private Task? _animationTask;
        private CustomEffectMode _currentMode = CustomEffectMode.None;
        private byte _brightness = 100;
        private int _speed = 50;
        private Color _activeBrushColor = Color.FromArgb(0, 240, 255); // Default Predator
        private readonly Color[] _zoneColors = new Color[4];
        private readonly Random _rng = new();
        private readonly object _lock = new();
        // Serializes start and stop, so two callers cannot leave two animation loops running.
        // The animation loop itself must never take this lock.
        private readonly object _lifecycle = new();
        // Unchanged frames are repeated only this often, in case the firmware overwrote the zones.
        internal const double UnchangedFrameRefreshMs = 1000;
        private volatile bool _isDisposed;
        private int _lightingGeneration;
        private int _idleTimeoutSeconds;
        private bool _idleDimmed;
        private readonly NitroController.Core.Services.AsyncChangeSignal _idleWake = new();
        private bool _hardwareTimeoutSuppressed;
        private bool _forceHwDispatch;
        private bool _hasLastFrame;
        private readonly Color[] _lastFrame = new Color[4];
        private double _beatEnvelope;
        private long _lastBeatTicks;
        private readonly double[] _typingEnergy = new double[4];
        private long _lastTypingTicks;
        private bool _typingSubscribed;
        private Color? _modeFlashColor;
        private long _modeFlashUntilTicks;
        private static readonly Color[] IdleOffFrame =
        {
            Color.Black, Color.Black, Color.Black, Color.Black
        };

        /// <summary>
        /// Fired every frame (~33 FPS) with the current 4-zone colors for UI visualizer preview.
        /// </summary>
        public event Action<Color[]>? FrameUpdated;

        private Action<Color[], bool>? _idleStateChanged;
        private bool? _lastPublishedIdleState;
        /// <summary>Fired on the next frame after subscribing or starting, then only when software idle changes.</summary>
        public event Action<Color[], bool>? IdleStateChanged
        {
            add
            {
                lock (_lock)
                {
                    _idleStateChanged += value;
                    _lastPublishedIdleState = null;
                }
            }
            remove { lock (_lock) _idleStateChanged -= value; }
        }

        internal void PublishIdleStateFrame(Color[] frame, bool idleOff)
        {
            Action<Color[], bool>? changed;
            lock (_lock)
            {
                if (_lastPublishedIdleState == idleOff) return;
                _lastPublishedIdleState = idleOff;
                changed = _idleStateChanged;
            }
            // A subscriber can schedule another lighting write; never invoke it while holding the engine lock.
            changed?.Invoke(frame, idleOff);
        }

        public CustomEffectMode CurrentMode
        {
            get { lock (_lock) return _currentMode; }
        }
        public bool IsRunning
        {
            get { lock (_lock) return _currentMode != CustomEffectMode.None && _cts != null && !_cts.IsCancellationRequested; }
        }
        /// <summary>True while the software idle timeout has forced the keyboard backlight off.</summary>
        public bool IsIdleDimmed
        {
            get { lock (_lock) return _idleDimmed; }
        }

        public Color ActiveBrushColor
        {
            get { lock (_lock) return _activeBrushColor; }
            set { lock (_lock) _activeBrushColor = value; }
        }

        public CustomLightingEffectsEngine(WmiController wmi)
            : this(wmi, () => new ScreenAmbientSampler()) { }

        internal CustomLightingEffectsEngine(ILightingFrameSink sink, Func<IAmbientZoneSource> createAmbientSource)
        {
            _wmi = sink;
            _createAmbientSource = createAmbientSource;
            for (int i = 0; i < 4; i++)
            {
                _zoneColors[i] = _wmi.ZoneColors[i];
            }
        }

        public void SetSpeed(byte speed)
        {
            lock (_lock)
            {
                _speed = Math.Clamp((int)speed, 0, 100);
            }
        }

        /// <summary>
        /// Briefly flashes all 4 zones in the operating mode's signature color, then seamlessly
        /// resumes either the running software effect or the previously saved lighting state.
        /// </summary>
        public void TriggerModeFlash(Color flashColor, byte brightness = 100, int durationMs = 550, Action? restoreAfterStatic = null)
        {
            if (_isDisposed) return;
            int clampedMs = Math.Clamp(durationMs, 150, 2000);
            if (IsRunning)
            {
                lock (_lock)
                {
                    _modeFlashColor = flashColor;
                    _modeFlashUntilTicks = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * (clampedMs / 1000.0));
                    _forceHwDispatch = true;
                }
                return;
            }

            // Static / hardware mode: perform a brief non-blocking flash then invoke restore callback
            // only if no newer lighting edit/effect happened during the flash window.
            int gen = Interlocked.Increment(ref _lightingGeneration);
            _ = Task.Run(async () =>
            {
                try
                {
                    // A newer lighting write owns the keyboard; do not paint the flash over it.
                    if (_isDisposed || Volatile.Read(ref _lightingGeneration) != gen) return;
                    var flashFrame = new[] { flashColor, flashColor, flashColor, flashColor };
                    _wmi.SetZoneColors(flashFrame, Math.Clamp(brightness, (byte)20, (byte)100), animationFrame: false);
                    if (Volatile.Read(ref _lightingGeneration) != gen)
                    {
                        // Something else wrote at the same moment and either write may have landed last.
                        if (!_isDisposed && !IsRunning) restoreAfterStatic?.Invoke();
                        return;
                    }
                    await Task.Delay(clampedMs).ConfigureAwait(false);
                    if (!_isDisposed && !IsRunning && Volatile.Read(ref _lightingGeneration) == gen)
                        restoreAfterStatic?.Invoke();
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
            });
        }

        /// <summary>
        /// Starts a custom dynamic software effect.
        /// </summary>
        public void StartEffect(CustomEffectMode mode, byte brightness, int speed)
        {
            lock (_lifecycle) StartEffectCore(mode, brightness, speed);
        }

        private void StartEffectCore(CustomEffectMode mode, byte brightness, int speed)
        {
            // Join the previous loop so two writers cannot overlap on the HID gate.
            StopAndWait();
            if (_isDisposed) return;

            if (mode is CustomEffectMode.None or CustomEffectMode.CpuHeatmap or CustomEffectMode.BatteryFuelGauge
                or CustomEffectMode.OceanTide or CustomEffectMode.IceCrystal)
                return;

            CancellationToken token;
            lock (_lock)
            {
                _currentMode = mode;
                _brightness = Math.Clamp(brightness, (byte)0, (byte)100);
                _speed = Math.Clamp(speed, 0, 100);
                _idleDimmed = false;
                _lastPublishedIdleState = null;
                _forceHwDispatch = true;
                _hasLastFrame = false;
                _cts = new CancellationTokenSource();
                token = _cts.Token;
            }

            KeyboardActivity.NoteKeyDown();
            if (mode == CustomEffectMode.ReactiveTyping)
            {
                lock (_lock)
                {
                    Array.Clear(_typingEnergy, 0, 4);
                    _lastTypingTicks = Stopwatch.GetTimestamp();
                    if (!_typingSubscribed)
                    {
                        KeyboardActivity.KeyPressed += OnReactiveKeyPressed;
                        _typingSubscribed = true;
                    }
                }
            }

            Interlocked.Increment(ref _lightingGeneration);
            lock (_lock)
            {
                _animationTask = Task.Run(() => AnimationLoopAsync(token));
            }
            AppLogger.Log($"CustomLightingEffectsEngine: Started effect {mode} (speed={speed}, brightness={brightness}).");
        }

        /// <summary>
        /// Updates the brightness of the active effect.
        /// </summary>
        public void SetBrightness(byte brightness)
        {
            lock (_lock)
            {
                _brightness = Math.Clamp(brightness, (byte)0, (byte)100);
                // The loop writes it with its next frame. A second write from here could land
                // after the idle-off write and light a keyboard that is meant to be dark.
                _forceHwDispatch = true;
            }
        }

        public bool TryCopyLastFrame(Color[] destination)
        {
            if (destination is not { Length: >= 4 })
                return false;

            lock (_lock)
            {
                if (!_hasLastFrame)
                    return false;
                Array.Copy(_lastFrame, destination, 4);
                return true;
            }
        }

        /// <summary>
        /// Seconds without a keypress before the software effect turns the backlight off.
        /// Mouse movement and clicks do not count. The EC timeout stays at 0 while an effect is running so animation frames cannot reset it.
        /// </summary>
        public void SetIdleTimeoutSeconds(int seconds)
        {
            lock (_lock)
            {
                if (_idleTimeoutSeconds == Math.Max(0, seconds)) return;
                _idleTimeoutSeconds = Math.Max(0, seconds);
                if (_idleTimeoutSeconds == 0)
                    _idleDimmed = false;
            }

            _idleWake.Pulse();

            if (IsRunning && seconds > 0)
                SuppressHardwareTimeout();
        }

        /// <summary>
        /// Stops any currently active software lighting effect.
        /// </summary>
        public void Stop()
        {
            Interlocked.Increment(ref _lightingGeneration);
            lock (_lock)
            {
                if (_typingSubscribed)
                {
                    KeyboardActivity.KeyPressed -= OnReactiveKeyPressed;
                    _typingSubscribed = false;
                }
                _currentMode = CustomEffectMode.None;
                _idleDimmed = false;
                if (_cts != null)
                {
                    try
                    {
                        _cts.Cancel();
                        _cts.Dispose();
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    _cts = null;
                }
                _animationTask = null;
            }

            RestoreHardwareTimeout();
        }

        /// <summary>
        /// Background apply/shutdown path only: finish the cancelled animation before
        /// issuing a static write or starting its replacement. Never call from FrameUpdated.
        /// </summary>
        public void StopAndWait()
        {
            lock (_lifecycle) StopAndWaitCore();
        }

        private void StopAndWaitCore()
        {
            Task? animation;
            lock (_lock) animation = _animationTask;
            Stop();
            if (animation is null) return;
            try { animation.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppLogger.Error($"Lighting animation stopped with an error: {ex}"); }
        }

        private void WakeIdle() => _idleWake.Pulse();

        private void SuppressHardwareTimeout()
        {
            bool suppress;
            lock (_lock)
            {
                suppress = _currentMode != CustomEffectMode.None
                    && _idleTimeoutSeconds > 0
                    && !_hardwareTimeoutSuppressed;
                if (suppress)
                    _hardwareTimeoutSuppressed = true;
            }

            if (suppress)
                TrySetHardwareTimeout(0);
        }

        private void RestoreHardwareTimeout()
        {
            int seconds;
            bool restore;
            lock (_lock)
            {
                restore = _hardwareTimeoutSuppressed;
                _hardwareTimeoutSuppressed = false;
                seconds = _idleTimeoutSeconds;
            }

            if (restore)
                TrySetHardwareTimeout(seconds);
        }

        /// <summary>Firmware without the timeout setting must not stop an effect or keep a loop from being joined.</summary>
        private void TrySetHardwareTimeout(int seconds)
        {
            try { _wmi.SetLedTimeoutSeconds(seconds); }
            catch (Exception ex) { AppLogger.Log($"CustomLightingEffectsEngine: keyboard timeout not changed: {ex.Message}"); }
        }

        /// <summary>
        /// Decides whether a frame goes to the keyboard. Changed frames keep the effect's own write limit;
        /// a frame the keyboard already shows is repeated only after <paramref name="refreshMs"/>.
        /// </summary>
        internal static bool ShouldDispatchFrame(ReadOnlySpan<Color> frame, byte brightness,
            ReadOnlySpan<Color> sentFrame, int sentBrightness, double elapsedMs, double throttleMs, double refreshMs, bool force)
        {
            if (force || sentBrightness < 0) return true;
            bool changed = brightness != sentBrightness;
            for (int i = 0; i < 4 && !changed; i++)
                changed = frame[i].R != sentFrame[i].R || frame[i].G != sentFrame[i].G || frame[i].B != sentFrame[i].B;
            return elapsedMs >= (changed ? throttleMs : refreshMs);
        }

        private async Task AnimationLoopAsync(CancellationToken ct)
        {
            double step = 0;
            int frameCount = 0;
            long lastHwDispatch = 0;
            Color[] frame = new Color[4];
            Color[] sentFrame = new Color[4];
            int sentBrightness = -1; // Nothing sent yet.
            Color[] ambientFrame = new Color[4];
            bool hasAmbientFrame = false;
            // Owned by this loop alone, so a loop that is ending cannot dispose its successor's.
            IAmbientZoneSource? ambientSampler = null;
            NitroController.Audio.SystemAudioPeakMeter? audioPeakMeter = null;

            try
            {
            while (!ct.IsCancellationRequested && !_isDisposed)
            {
                try
                {
                    // Software-effect loop only (hardware DYN modes do not use this engine).
                    const int frameIntervalMs = 28; // ~35 FPS for preview + zone color generation
                    int speedSnap;
                    CustomEffectMode modeSnap;
                    lock (_lock)
                    {
                        speedSnap = _speed;
                        modeSnap = _currentMode;
                    }
                    double speedStep = 0.03 + (speedSnap / 100.0) * 0.32;
                    step += speedStep;
                    frameCount++;

                    int hwThrottleMs = Math.Max(70, 180 - (int)(speedSnap * 1.1));
                    double refreshMs = UnchangedFrameRefreshMs;

                    switch (modeSnap)
                    {
                        case CustomEffectMode.RainbowCycle:
                            GenerateRainbowCycleFrame(frame, step);
                            break;

                        case CustomEffectMode.PoliceStrobe:
                            hwThrottleMs = Math.Max(80, 220 - (int)(speedSnap * 1.4));
                            // A phase shorter than the write limit can show the keyboard the same color every time.
                            GeneratePoliceStrobeFrame(frame, frameCount, (hwThrottleMs + frameIntervalMs - 1) / frameIntervalMs);
                            break;

                        case CustomEffectMode.FireEmber:
                            GenerateFireEmberFrame(frame, step);
                            break;

                        case CustomEffectMode.MatrixCascade:
                            GenerateMatrixCascadeFrame(frame, frameCount);
                            break;

                        case CustomEffectMode.CylonScanner:
                            GenerateCylonScannerFrame(frame, frameCount);
                            break;

                        case CustomEffectMode.AuroraDrift:
                            GenerateAuroraDriftFrame(frame, step);
                            break;

                        case CustomEffectMode.Heartbeat:
                            GenerateHeartbeatFrame(frame, step);
                            break;

                        case CustomEffectMode.LightningStorm:
                            GenerateLightningStormFrame(frame, frameCount);
                            hwThrottleMs = Math.Max(50, 140 - (int)(_speed * 0.8));
                            break;

                        case CustomEffectMode.Starlight:
                            GenerateStarlightFrame(frame, step);
                            break;

                        case CustomEffectMode.NeonPulse:
                            GenerateNeonPulseFrame(frame, step);
                            break;

                        case CustomEffectMode.PlasmaOrb:
                            GeneratePlasmaOrbFrame(frame, step);
                            break;

                        case CustomEffectMode.GlitchStorm:
                            GenerateGlitchStormFrame(frame, frameCount);
                            hwThrottleMs = Math.Max(40, 120 - (int)(_speed * 0.8));
                            break;

                        case CustomEffectMode.BioHazard:
                            GenerateBioHazardFrame(frame, step);
                            break;

                        case CustomEffectMode.SolarFlare:
                            GenerateSolarFlareFrame(frame, frameCount);
                            hwThrottleMs = Math.Max(55, 160 - (int)(_speed * 1.0));
                            break;

                        case CustomEffectMode.ScreenAmbient:
                            ambientSampler ??= _createAmbientSource();
                            // Low-rate screen capture (~6 FPS, <0.15% CPU) paired with silky sub-frame lerp:
                            // HID/ENEK glides smoothly at ~18 Hz (55 ms); WMI-only stays capped at 5 Hz (200 ms)
                            // to avoid ACPI DPC / audio crackling latency.
                            ambientSampler.TransitionTauMs = Math.Clamp(340.0 - (_speed * 2.4), 90.0, 340.0);
                            hwThrottleMs = _wmi.IsEnekRgbAvailable ? 55 : 200;
                            // Screen settled: no repeats at all once the keyboard shows the settled frame.
                            refreshMs = double.PositiveInfinity;
                            if (ambientSampler.TrySampleZones(frame, out bool ambientChanged))
                            {
                                // Keep the settled screen colors apart from the last shown frame, which
                                // can be the idle-off frame or a mode flash.
                                if (ambientChanged || !hasAmbientFrame)
                                {
                                    Array.Copy(frame, ambientFrame, 4);
                                    hasAmbientFrame = true;
                                }
                                else
                                    Array.Copy(ambientFrame, frame, 4);
                            }
                            else
                            {
                                for (int i = 0; i < 4; i++) frame[i] = _zoneColors[i];
                            }
                            break;

                        case CustomEffectMode.AmbientBeat:
                            ambientSampler ??= _createAmbientSource();
                            audioPeakMeter ??= new NitroController.Audio.SystemAudioPeakMeter();
                            ambientSampler.TransitionTauMs = Math.Clamp(340.0 - (_speed * 2.4), 90.0, 340.0);
                            hwThrottleMs = _wmi.IsEnekRgbAvailable ? 55 : 200;
                            if (!ambientSampler.TrySampleZones(frame, out _))
                            {
                                for (int i = 0; i < 4; i++) frame[i] = _zoneColors[i];
                            }
                            long beatNow = Stopwatch.GetTimestamp();
                            double beatDtMs = _lastBeatTicks > 0
                                ? Stopwatch.GetElapsedTime(_lastBeatTicks, beatNow).TotalMilliseconds
                                : 28.0;
                            _lastBeatTicks = beatNow;
                            float peak = audioPeakMeter.ReadPeakLevel();
                            double beatScale = NitroController.Audio.SystemAudioPeakMeter.ComputeBeatEnvelope(_beatEnvelope, peak, beatDtMs, minFloor: 0.34);
                            _beatEnvelope = Math.Clamp((beatScale - 0.34) / 0.66, 0.0, 1.0);
                            for (int i = 0; i < 4; i++)
                            {
                                frame[i] = Color.FromArgb(
                                    Math.Clamp((int)Math.Round(frame[i].R * beatScale), 0, 255),
                                    Math.Clamp((int)Math.Round(frame[i].G * beatScale), 0, 255),
                                    Math.Clamp((int)Math.Round(frame[i].B * beatScale), 0, 255));
                            }
                            break;

                        case CustomEffectMode.ReactiveTyping:
                            hwThrottleMs = _wmi.IsEnekRgbAvailable ? 45 : 140;
                            GenerateReactiveTypingFrame(frame);
                            break;

                        default:
                            for (int i = 0; i < 4; i++) frame[i] = _zoneColors[i];
                            break;
                    }

                    // Overlay active mode-change flash if within its brief display window.
                    Color? activeFlash;
                    lock (_lock)
                    {
                        if (_modeFlashColor.HasValue && Stopwatch.GetTimestamp() < _modeFlashUntilTicks)
                            activeFlash = _modeFlashColor;
                        else
                        {
                            _modeFlashColor = null;
                            activeFlash = null;
                        }
                    }
                    if (activeFlash is Color fc)
                    {
                        for (int i = 0; i < 4; i++) frame[i] = fc;
                    }

                    int timeoutSeconds;
                    lock (_lock)
                    {
                        timeoutSeconds = _idleTimeoutSeconds;
                    }

                    if (timeoutSeconds > 0)
                    {
                        SuppressHardwareTimeout();
                        uint lastInputTick = KeyboardActivity.LastKeyTick;
                        if (GetIdleSeconds(lastInputTick) >= timeoutSeconds)
                        {
                            lock (_lock)
                            {
                                _idleDimmed = true;
                                Array.Copy(IdleOffFrame, _lastFrame, 4);
                                _hasLastFrame = true;
                            }

                            _wmi.SetZoneColors(IdleOffFrame, 0, animationFrame: false);
                            FrameUpdated?.Invoke(IdleOffFrame);
                            PublishIdleStateFrame(IdleOffFrame, idleOff: true);
                            AppLogger.Log($"CustomLightingEffectsEngine: backlight off after {timeoutSeconds}s idle. Animation stopped.");

                            KeyboardActivity.KeyDown += WakeIdle;
                            try
                            {
                                while (!ct.IsCancellationRequested && !_isDisposed)
                                {
                                    // Observe first, then inspect state: a key or settings change
                                    // between the check and await cannot be lost.
                                    Task changed = _idleWake.WaitAsync(ct);
                                    int stillTimeout;
                                    lock (_lock) { stillTimeout = _idleTimeoutSeconds; }
                                    bool keyPressed = KeyboardActivity.LastKeyTick != lastInputTick;
                                    if (stillTimeout <= 0 || keyPressed)
                                    {
                                        lock (_lock)
                                        {
                                            _idleDimmed = false;
                                            _forceHwDispatch = true;
                                        }
                                        if (keyPressed)
                                            AppLogger.Log("CustomLightingEffectsEngine: backlight restored after input.");
                                        break;
                                    }
                                    await changed.ConfigureAwait(false);
                                }
                            }
                            finally { KeyboardActivity.KeyDown -= WakeIdle; }
                            continue;
                        }
                    }

                    // 1. UI / cover-sync preview only when someone is listening
                    FrameUpdated?.Invoke(frame);
                    PublishIdleStateFrame(frame, idleOff: false);

                    byte brightness;
                    bool forceHw;
                    lock (_lock)
                    {
                        brightness = _brightness;
                        forceHw = _forceHwDispatch;
                        _forceHwDispatch = false;
                        Array.Copy(frame, _lastFrame, 4);
                        _hasLastFrame = true;
                    }

                    // 2. Throttled dispatch to physical keyboard via direct ENEK5130 HID / WMI
                    long now = Stopwatch.GetTimestamp();
                    if (ShouldDispatchFrame(frame, brightness, sentFrame, sentBrightness,
                        Stopwatch.GetElapsedTime(lastHwDispatch, now).TotalMilliseconds, hwThrottleMs, refreshMs, forceHw))
                    {
                        lastHwDispatch = now;
                        _wmi.SetZoneColors(frame, brightness, animationFrame: !forceHw);
                        Array.Copy(frame, sentFrame, 4);
                        sentBrightness = brightness;
                    }

                    await Task.Delay(frameIntervalMs, ct);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    AppLogger.Error($"CustomLightingEffectsEngine stopped after a frame failure: {ex}");
                    Stop(); // This is the animation task itself: never join it from here.
                    break;
                }
            }
            }
            finally
            {
                try { ambientSampler?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                try { audioPeakMeter?.Dispose(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            }
        }

        #region Effect Generators

        private void OnReactiveKeyPressed(int vkCode)
        {
            int zone = KeyboardActivity.MapVkCodeToZone(vkCode);
            lock (_lock)
            {
                _typingEnergy[zone] = 1.0;
                if (zone > 0) _typingEnergy[zone - 1] = Math.Max(_typingEnergy[zone - 1], 0.38);
                if (zone < 3) _typingEnergy[zone + 1] = Math.Max(_typingEnergy[zone + 1], 0.38);
                // No forced write: the resting glow is not rewritten, so a first key shows at once,
                // and fast typing or key repeat stays within the transport's write limit.
            }
        }

        private void GenerateReactiveTypingFrame(Color[] frame)
        {
            long now = Stopwatch.GetTimestamp();
            double dtMs = _lastTypingTicks > 0
                ? Math.Clamp(Stopwatch.GetElapsedTime(_lastTypingTicks, now).TotalMilliseconds, 8.0, 250.0)
                : 28.0;
            _lastTypingTicks = now;

            // Speed slider controls fade-out responsiveness (higher speed = snappier decay).
            double decayTauMs = Math.Clamp(520.0 - (_speed * 3.8), 110.0, 520.0);
            double decayFactor = Math.Exp(-dtMs / decayTauMs);

            Color brush;
            double[] energy = new double[4];
            lock (_lock)
            {
                brush = _activeBrushColor.IsEmpty ? Color.FromArgb(0, 229, 255) : _activeBrushColor;
                for (int i = 0; i < 4; i++)
                {
                    _typingEnergy[i] *= decayFactor;
                    if (_typingEnergy[i] < 0.01) _typingEnergy[i] = 0.0;
                    energy[i] = _typingEnergy[i];
                }
            }

            const double baseGlow = 0.16;
            for (int i = 0; i < 4; i++)
            {
                double intensity = baseGlow + (1.0 - baseGlow) * energy[i];
                // Subtle white-hot highlight right on keystroke peak for tactile pop.
                double whiteLift = Math.Max(0.0, (energy[i] - 0.72) / 0.28) * 0.35;
                int r = Math.Clamp((int)Math.Round((brush.R * intensity) + (255 - brush.R * intensity) * whiteLift), 0, 255);
                int g = Math.Clamp((int)Math.Round((brush.G * intensity) + (255 - brush.G * intensity) * whiteLift), 0, 255);
                int b = Math.Clamp((int)Math.Round((brush.B * intensity) + (255 - brush.B * intensity) * whiteLift), 0, 255);
                frame[i] = Color.FromArgb(r, g, b);
            }
        }

        private void GenerateRainbowCycleFrame(Color[] frame, double step)
        {
            for (int i = 0; i < 4; i++)
            {
                float hue = (float)((step * 48.0 + i * 90.0) % 360.0);
                frame[i] = HsvToRgb(hue, 1f, 1f);
            }
        }

        internal static void GeneratePoliceStrobeFrame(Color[] frame, int frameCount, int framesPerPhase)
        {
            bool isBluePhase = ((frameCount / framesPerPhase) % 2) == 0;
            Color blue = Color.FromArgb(0, 85, 255);
            Color red = Color.FromArgb(255, 0, 34);
            Color off = Color.FromArgb(5, 5, 10);

            frame[0] = isBluePhase ? blue : off;
            frame[1] = isBluePhase ? blue : off;
            frame[2] = isBluePhase ? off : red;
            frame[3] = isBluePhase ? off : red;
        }

        private void GenerateFireEmberFrame(Color[] frame, double step)
        {
            double f1 = Math.Sin(step * 1.8) * 0.15 + Math.Sin(step * 3.7) * 0.1;
            double f2 = Math.Sin(step * 1.8 + 1.2) * 0.18 + Math.Sin(step * 4.1 + 0.5) * 0.12;
            double f3 = Math.Sin(step * 1.8 + 2.4) * 0.16 + Math.Sin(step * 3.3 + 1.1) * 0.11;
            double f4 = Math.Sin(step * 1.8 + 3.6) * 0.19 + Math.Sin(step * 4.5 + 2.0) * 0.13;

            frame[0] = EmberColor(0.85 + f1);
            frame[1] = EmberColor(0.95 + f2);
            frame[2] = EmberColor(0.90 + f3);
            frame[3] = EmberColor(0.80 + f4);
        }

        private void GenerateMatrixCascadeFrame(Color[] frame, int frameCount)
        {
            int headPos = (frameCount / 3) % 6;
            for (int i = 0; i < 4; i++)
            {
                if (i == headPos)
                    frame[i] = Color.FromArgb(57, 255, 20);      // Bright electric green head
                else if (i == headPos - 1)
                    frame[i] = Color.FromArgb(0, 150, 25);      // Trailing phosphor
                else if (i == headPos - 2)
                    frame[i] = Color.FromArgb(0, 55, 12);       // Fading trail
                else
                    frame[i] = Color.FromArgb(0, 16, 4);        // Ambient matrix dark
            }
        }

        private void GenerateCylonScannerFrame(Color[] frame, int frameCount)
        {
            int[] seq = { 0, 1, 2, 3, 2, 1 };
            int active = seq[(frameCount / 3) % seq.Length];
            Color beam = _activeBrushColor.IsEmpty ? Color.FromArgb(255, 0, 50) : _activeBrushColor;
            Color dim = Color.FromArgb(12, 0, 6);

            for (int i = 0; i < 4; i++)
            {
                frame[i] = (i == active) ? beam : dim;
            }
        }

        private void GenerateAuroraDriftFrame(Color[] frame, double step)
        {
            double a1 = (Math.Sin(step * 0.45) + 1.0) / 2.0;
            double a2 = (Math.Sin(step * 0.45 + 0.85) + 1.0) / 2.0;
            double a3 = (Math.Sin(step * 0.45 + 1.70) + 1.0) / 2.0;
            double a4 = (Math.Sin(step * 0.45 + 2.55) + 1.0) / 2.0;

            Color teal = Color.FromArgb(0, 245, 212);
            Color violet = Color.FromArgb(123, 44, 191);

            frame[0] = LerpColor(teal, violet, (float)a1);
            frame[1] = LerpColor(teal, violet, (float)a2);
            frame[2] = LerpColor(teal, violet, (float)a3);
            frame[3] = LerpColor(teal, violet, (float)a4);
        }

        private void GenerateHeartbeatFrame(Color[] frame, double step)
        {
            Color c = _activeBrushColor.IsEmpty ? Color.FromArgb(255, 24, 64) : _activeBrushColor;
            double t = (step * 0.42) % 1.0;
            double pulse;
            if (t < 0.10) pulse = t / 0.10;
            else if (t < 0.20) pulse = 1.0 - ((t - 0.10) / 0.10);
            else if (t < 0.30) pulse = ((t - 0.20) / 0.10) * 0.62;
            else if (t < 0.40) pulse = 0.62 - ((t - 0.30) / 0.10) * 0.62;
            else pulse = 0.08;

            Color lit = ScaleColor(c, (float)Math.Clamp(pulse, 0.08, 1.0));
            for (int i = 0; i < 4; i++)
                frame[i] = lit;
        }

        private void GenerateLightningStormFrame(Color[] frame, int frameCount)
        {
            Color sky = Color.FromArgb(8, 10, 28);
            for (int i = 0; i < 4; i++)
                frame[i] = sky;

            int gap = Math.Max(5, 22 - _speed / 6);
            bool strike = (frameCount % gap) == 0 || _rng.NextDouble() < 0.06;
            if (!strike)
                return;

            int z = _rng.Next(4);
            Color bolt = _rng.NextDouble() < 0.45
                ? Color.FromArgb(235, 245, 255)
                : Color.FromArgb(110, 170, 255);
            frame[z] = bolt;
            if (z > 0) frame[z - 1] = ScaleColor(bolt, 0.32f);
            if (z < 3) frame[z + 1] = ScaleColor(bolt, 0.32f);
        }

        private void GenerateStarlightFrame(Color[] frame, double step)
        {
            Color night = Color.FromArgb(6, 8, 20);
            Color star = Color.FromArgb(210, 225, 255);
            for (int i = 0; i < 4; i++)
            {
                double twinkle = (Math.Sin(step * 1.35 + i * 1.73) + 1.0) / 2.0;
                twinkle = Math.Pow(twinkle, 5.0);
                frame[i] = LerpColor(night, star, (float)twinkle);
            }
        }

        /// <summary>
        /// NeonPulse – User brush color breathing with a sharp attack/slow decay giving a neon sign flicker character.
        /// All zones throb in sync. At the peak a bright near-white flash fires before decaying slowly.
        /// Uses <paramref name="step"/> (continuous time).
        /// </summary>
        private void GenerateNeonPulseFrame(Color[] frame, double step)
        {
            Color base_ = _activeBrushColor.IsEmpty ? Color.FromArgb(255, 0, 255) : _activeBrushColor;

            // Normalise step to [0,1) cycle. Speed influences cycle length via speedStep accumulation.
            double t = (step * 0.28) % 1.0;

            // Sharp attack (0→peak in 8% of cycle) then slow exponential decay back to dim.
            double pulse;
            if (t < 0.08)
            {
                // Fast linear ramp up
                pulse = t / 0.08;
            }
            else
            {
                // Slow exponential decay
                double decay = (t - 0.08) / 0.92;
                pulse = Math.Exp(-decay * 3.5);
            }
            pulse = Math.Clamp(pulse, 0.04, 1.0);

            // At peak, flash toward white (neon over-drive)
            Color lit;
            if (pulse > 0.88)
            {
                float blend = (float)((pulse - 0.88) / 0.12); // 0→1 as pulse→1
                Color overdriven = LerpColor(base_, Color.White, blend * 0.65f);
                lit = ScaleColor(overdriven, (float)pulse);
            }
            else
            {
                lit = ScaleColor(base_, (float)pulse);
            }

            for (int i = 0; i < 4; i++)
                frame[i] = lit;
        }

        /// <summary>
        /// PlasmaOrb – Swirling hue-rotation plasma across zones. Each zone has a phase-offset sine wave on
        /// the HSV hue that oscillates back-and-forth rather than cycling continuously (unlike RainbowCycle).
        /// Uses <paramref name="step"/> (continuous time).
        /// </summary>
        private void GeneratePlasmaOrbFrame(Color[] frame, double step)
        {
            // Hue oscillates ±120° around a rotating center so it feels "swirling" not just cycling.
            double centerHue = (step * 22.0) % 360.0;
            for (int i = 0; i < 4; i++)
            {
                double phase = i * (Math.PI / 2.0); // 90° apart per zone
                double swing = Math.Sin(step * 0.6 + phase) * 110.0; // ±110° hue swing
                float hue = (float)((centerHue + swing + 360.0) % 360.0);
                // Saturation pulses slightly for extra life
                float sat = (float)(0.80 + Math.Sin(step * 1.1 + phase) * 0.20);
                frame[i] = HsvToRgb(hue, Math.Clamp(sat, 0.6f, 1f), 1f);
            }
        }

        /// <summary>
        /// GlitchStorm – Cyberpunk RGB corruption. Normally all zones are very dark. Randomly triggers
        /// glitch bursts on 1–3 zones simultaneously with random saturated colors and very short duration.
        /// Uses <paramref name="frameCount"/> and <c>_rng</c>.
        /// </summary>
        private void GenerateGlitchStormFrame(Color[] frame, int frameCount)
        {
            Color dark = Color.FromArgb(4, 4, 8);
            for (int i = 0; i < 4; i++)
                frame[i] = dark;

            // Base glitch probability scales with speed.
            double glitchChance = 0.04 + (_speed / 100.0) * 0.22;

            // Periodic forced burst so it never feels completely dead.
            int burstPeriod = Math.Max(8, 35 - (int)(_speed * 0.27));
            bool forcedBurst = (frameCount % burstPeriod) == 0;

            if (!forcedBurst && _rng.NextDouble() > glitchChance)
                return;

            // Determine how many zones to glitch simultaneously (1–3).
            int glitchCount = forcedBurst ? _rng.Next(2, 4) : _rng.Next(1, 3);
            for (int g = 0; g < glitchCount; g++)
            {
                int z = _rng.Next(4);
                // Pick a fully saturated random hue.
                float hue = (float)(_rng.NextDouble() * 360.0);
                // Occasionally spike to near-white for a "data corruption" flash.
                Color glitchColor = _rng.NextDouble() < 0.18
                    ? Color.FromArgb(240, 240, 255)
                    : HsvToRgb(hue, 1f, 1f);
                frame[z] = glitchColor;
            }
        }

        /// <summary>
        /// BioHazard – Toxic green/yellow ripple. A bright lime/yellow-green pulse ripples
        /// through zones 0→1→2→3→2→1 (ping-pong) with a trailing glow. Uses smooth lerp.
        /// Uses <paramref name="step"/> (continuous time).
        /// </summary>
        private void GenerateBioHazardFrame(Color[] frame, double step)
        {
            Color ambient = Color.FromArgb(5, 28, 2);
            Color midGlow = Color.FromArgb(60, 180, 0);
            Color peak = Color.FromArgb(180, 255, 0); // Bright yellow-green

            // Ping-pong: position in [0, 6) maps zone 0→1→2→3→2→1 (length 6 steps)
            double pos = (step * 0.55) % 6.0;

            for (int i = 0; i < 4; i++)
            {
                // Mirror index for ping-pong
                double mirrorPos = pos <= 3.0 ? pos : 6.0 - pos;
                double dist = Math.Abs(mirrorPos - i);
                double t;
                if (dist < 0.5)
                    t = 1.0 - dist * 1.5; // Peak bright
                else if (dist < 1.5)
                    t = Math.Max(0.0, 0.55 - (dist - 0.5) * 0.55); // Trailing glow
                else
                    t = 0.0;

                // Blend: low → midGlow → peak
                Color zoneColor;
                if (t > 0.6)
                    zoneColor = LerpColor(midGlow, peak, (float)((t - 0.6) / 0.4));
                else if (t > 0.0)
                    zoneColor = LerpColor(ambient, midGlow, (float)(t / 0.6));
                else
                    zoneColor = ambient;

                frame[i] = zoneColor;
            }
        }

        /// <summary>
        /// SolarFlare – Coronal heat simulation. Base is deep red/orange. Bright flares of yellow-white
        /// randomly erupt on individual zones and quickly decay. Similar to LightningStorm but warm.
        /// Uses <paramref name="frameCount"/> and <c>_rng</c>.
        /// </summary>
        private void GenerateSolarFlareFrame(Color[] frame, int frameCount)
        {
            // Warm corona base — different brightness per zone for depth.
            Color[] coronaBase =
            {
                Color.FromArgb(100, 20, 0),
                Color.FromArgb(130, 35, 0),
                Color.FromArgb(110, 25, 0),
                Color.FromArgb(90,  18, 0),
            };

            for (int i = 0; i < 4; i++)
                frame[i] = coronaBase[i];

            // Eruption chance scales with speed.
            double eruptChance = 0.05 + (_speed / 100.0) * 0.18;
            int period = Math.Max(6, 28 - (int)(_speed * 0.22));
            bool periodic = (frameCount % period) == 0;

            if (!periodic && _rng.NextDouble() > eruptChance)
                return;

            // Choose eruption zone.
            int z = _rng.Next(4);

            // Pick eruption color: yellow-white to orange-white spectrum.
            double flareRoll = _rng.NextDouble();
            Color flare;
            if (flareRoll < 0.35)
                flare = Color.FromArgb(255, 255, 220); // Near-white solar peak
            else if (flareRoll < 0.65)
                flare = Color.FromArgb(255, 230, 80);  // Bright yellow
            else
                flare = Color.FromArgb(255, 160, 20);  // Orange-yellow

            frame[z] = flare;
            // Warm halo on adjacent zones (slower decay than lightning).
            if (z > 0) frame[z - 1] = LerpColor(coronaBase[z - 1], flare, 0.45f);
            if (z < 3) frame[z + 1] = LerpColor(coronaBase[z + 1], flare, 0.45f);
        }

        #endregion

        #region Color Utilities

        private static Color ScaleColor(Color c, float factor)
        {
            factor = Math.Clamp(factor, 0f, 1f);
            return Color.FromArgb(
                (int)Math.Round(c.R * factor),
                (int)Math.Round(c.G * factor),
                (int)Math.Round(c.B * factor)
            );
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            t = Math.Clamp(t, 0f, 1f);
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t)
            );
        }

        private static Color EmberColor(double intensity)
        {
            intensity = Math.Clamp(intensity, 0.0, 1.2);
            int r = (int)Math.Min(255, 255 * intensity);
            int g = (int)Math.Min(255, (55 + (intensity * 120)) * 0.75);
            int b = (int)Math.Min(255, (intensity * 18));
            return Color.FromArgb(r, g, b);
        }

        private static Color HsvToRgb(float hue, float saturation, float value)
        {
            hue = ((hue % 360f) + 360f) % 360f;
            saturation = Math.Clamp(saturation, 0f, 1f);
            value = Math.Clamp(value, 0f, 1f);

            float c = value * saturation;
            float x = c * (1f - Math.Abs((hue / 60f) % 2f - 1f));
            float m = value - c;
            float r, g, b;
            if (hue < 60f) { r = c; g = x; b = 0f; }
            else if (hue < 120f) { r = x; g = c; b = 0f; }
            else if (hue < 180f) { r = 0f; g = c; b = x; }
            else if (hue < 240f) { r = 0f; g = x; b = c; }
            else if (hue < 300f) { r = x; g = 0f; b = c; }
            else { r = c; g = 0f; b = x; }

            return Color.FromArgb(
                (int)Math.Round((r + m) * 255f),
                (int)Math.Round((g + m) * 255f),
                (int)Math.Round((b + m) * 255f));
        }

        #endregion

        private static int GetIdleSeconds(uint lastInputTick)
        {
            if (lastInputTick == 0)
                return 0;

            uint idleMs = unchecked((uint)Environment.TickCount - lastInputTick);
            return (int)(idleMs / 1000);
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            bool wasRunning = IsRunning;
            _isDisposed = true;
            StopAndWait();
            if (!wasRunning) return;
            // Nothing updates the keyboard after this. Leave the user's color instead of whatever
            // frame came last, which can be nearly black or the idle-off frame.
            try
            {
                Color[] rest = [_activeBrushColor, _activeBrushColor, _activeBrushColor, _activeBrushColor];
                _wmi.SetZoneColors(rest, _brightness, animationFrame: false);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }
}
