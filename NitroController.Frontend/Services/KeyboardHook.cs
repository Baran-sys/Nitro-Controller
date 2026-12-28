using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using Microsoft.Win32;

namespace NitroController.Frontend.Services
{
    [SupportedOSPlatform("windows")]
    public class KeyboardHook : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYUP = 0x0105;
        private const uint SC_PREDATOR = 0x75;
        private const uint SC_MODE_KEY = 0x85;
        private const uint VK_LWIN = 0x5B;
        private const uint VK_RWIN = 0x5C;
        private const uint VK_CONTROL = 0x11;
        private const uint VK_MENU = 0x12; // Alt
        private const uint VK_SHIFT = 0x10;
        private const uint VK_CAPITAL = 0x14;
        private const uint VK_INSERT = 0x2D;
        private const uint VK_P = 0x50;
        private const uint VK_F5 = 0x74;
        private const uint VK_F20 = 0x83;
        private const uint VK_F22 = 0x85;
        private const uint VK_F23 = 0x86;
        private const uint VK_F24 = 0x87;
        private const uint VK_NUMLOCK = 0x90;
        private const uint VK_SCROLL = 0x91;
        private const uint VK_MEDIA_NEXT_TRACK = 0xB0;
        private const uint VK_MEDIA_PREV_TRACK = 0xB1;
        private const uint VK_MEDIA_STOP = 0xB2;
        private const uint VK_MEDIA_PLAY_PAUSE = 0xB3;

        /// <summary>A Predator key held longer than this without a repeat or a combo was released unseen.</summary>
        internal const int PredatorHoldLimitMs = 5000;

        public static volatile bool WinKeyLocked;
        public static volatile bool GlobalToggleShortcutEnabled = true;
        public static volatile bool GlobalModeCycleHotkeyEnabled = true;
        public static volatile bool LockKeyOsdEnabled = true;
        private static volatile int _customModeKeyScanCode = -1;
        private static volatile int _customModeKeyVkCode = -1;

        /// <summary>Optional user-learned scan code for the physical Mode/Turbo key.</summary>
        public static int? CustomModeKeyScanCode
        {
            get { int v = _customModeKeyScanCode; return v >= 0 ? v : null; }
            set => _customModeKeyScanCode = value is >= 0 ? value.Value : -1;
        }

        /// <summary>Optional user-learned virtual-key code for the physical Mode/Turbo key.</summary>
        public static int? CustomModeKeyVkCode
        {
            get { int v = _customModeKeyVkCode; return v >= 0 ? v : null; }
            set => _customModeKeyVkCode = value is >= 0 ? value.Value : -1;
        }

        private Action<int, int>? _keyLearnCallback;
        private NitroController.Core.Input.HeldKey _globalToggleKey;
        private NitroController.Core.Input.HeldKey _globalModeCycleKey;
        private NitroController.Core.Input.HeldKey _capsLockKey;
        private NitroController.Core.Input.HeldKey _numLockKey;
        private NitroController.Core.Input.HeldKey _scrollLockKey;
        private NitroController.Core.Input.HeldKey _insertKey;
        private NitroController.Core.Input.HeldKey _learnedKey;
        private uint _learnedVkCode;
        private uint _learnedScanCode;
        private bool _leftWinPassedOn;
        private bool _rightWinPassedOn;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        private readonly Action _onPredatorSensePressed;
        private readonly Action<int>? _onPredatorNumberPressed;
        private readonly Action? _onPredatorRPressed;
        private readonly Action? _onModeKeyPressed;
        private readonly Action? _onModeCycleHotkey;
        private readonly Action<int>? _onBrightnessDelta;
        private readonly Action<int>? _onLockKeyToggled;
        private readonly Action? _onMediaKeyPressed;
        private readonly Action<NitroController.Core.Input.FnFunctionKind>? _onFnFunctionKeyPressed;
        private readonly LowLevelKeyboardProc _proc;
        private IntPtr _hookId = IntPtr.Zero;
        private Thread? _hookThread;
        private uint _hookThreadId;
        private readonly ManualResetEventSlim _hookReady = new(false);
        private bool _isDisposed;

        private NitroController.Core.Input.HeldKey _predatorKey;
        private NitroController.Core.Input.HeldKey _modeKey;
        private long _lastBrightnessKeyTicks;
        private bool _predatorUsedInCombo;
        private bool _predatorRComboDown;
        private bool _suppressPredatorReleaseAction;
        private int? _activePredatorNumber;
        private readonly System.Collections.Generic.HashSet<ulong> _seenUnknownOemKeys = new();

        public bool IsHookInstalled => _hookId != IntPtr.Zero;

        /// <summary>True while a one-shot Key Learn capture session is active.</summary>
        public bool IsLearningKey => Volatile.Read(ref _keyLearnCallback) != null;

        /// <summary>
        /// Starts a one-shot Key Learn session. The next key-down event is delivered to
        /// <paramref name="onCaptured"/> as (scanCode, vkCode) and suppressed from normal handling.
        /// </summary>
        public void BeginKeyLearn(Action<int, int> onCaptured)
        {
            ArgumentNullException.ThrowIfNull(onCaptured);
            Interlocked.Exchange(ref _keyLearnCallback, onCaptured);
        }

        /// <summary>Cancels any active Key Learn capture session.</summary>
        public void CancelKeyLearn()
        {
            Interlocked.Exchange(ref _keyLearnCallback, null);
        }

        public KeyboardHook(
            Action onPredatorSensePressed,
            Action<int>? onPredatorNumberPressed = null,
            Action? onPredatorRPressed = null,
            Action? onModeKeyPressed = null,
            Action<int>? onBrightnessDelta = null,
            Action<int>? onLockKeyToggled = null,
            Action? onMediaKeyPressed = null,
            Action<NitroController.Core.Input.FnFunctionKind>? onFnFunctionKeyPressed = null,
            Action? onModeCycleHotkey = null)
        {
            _onPredatorSensePressed = onPredatorSensePressed ?? throw new ArgumentNullException(nameof(onPredatorSensePressed));
            _onPredatorNumberPressed = onPredatorNumberPressed;
            _onPredatorRPressed = onPredatorRPressed;
            _onModeKeyPressed = onModeKeyPressed;
            _onModeCycleHotkey = onModeCycleHotkey;
            _onBrightnessDelta = onBrightnessDelta;
            _onLockKeyToggled = onLockKeyToggled;
            _onMediaKeyPressed = onMediaKeyPressed;
            _onFnFunctionKeyPressed = onFnFunctionKeyPressed;
            _proc = HookCallback;
            _hookThread = new Thread(HookThreadMain)
            {
                IsBackground = true,
                Name = "NitroControllerKeyboardHook",
                // Every key press on the PC waits for this thread, also while a game uses all cores.
                Priority = ThreadPriority.Highest
            };
            _hookThread.Start();
            _hookReady.Wait(TimeSpan.FromSeconds(2));
            try
            {
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                SystemEvents.SessionSwitch += OnSessionSwitch;
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) RequestReinstall();
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
                RequestReinstall();
        }

        /// <summary>
        /// Windows silently drops a hook that answered too slowly, which is likeliest around sleep, and gives no
        /// way to ask whether it is still there. Keys released on the lock screen never reach it either.
        /// </summary>
        private void RequestReinstall()
        {
            if (!_isDisposed && _hookThreadId != 0)
                PostThreadMessage(_hookThreadId, WM_REINSTALL_HOOK, IntPtr.Zero, IntPtr.Zero);
        }

        private void ReinstallHook()
        {
            try
            {
                IntPtr replacement = SetHook(_proc);
                if (replacement != IntPtr.Zero)
                {
                    if (_hookId != IntPtr.Zero) UnhookWindowsHookEx(_hookId);
                    _hookId = replacement;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
            ForgetHeldKeys();
        }

        internal void ForgetHeldKeys()
        {
            _globalToggleKey = _globalModeCycleKey = _capsLockKey = _numLockKey = _scrollLockKey = _insertKey = default;
            _learnedKey = _predatorKey = _modeKey = default;
            _leftWinPassedOn = _rightWinPassedOn = false;
            ResetPredatorCombo();
        }

        private void ResetPredatorCombo()
        {
            _predatorUsedInCombo = false;
            _predatorRComboDown = false;
            _suppressPredatorReleaseAction = false;
            _activePredatorNumber = null;
        }

        private void HookThreadMain()
        {
            _hookThreadId = GetCurrentThreadId();
            try
            {
                _hookId = SetHook(_proc);
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            _hookReady.Set();
            while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.hwnd == IntPtr.Zero && msg.message == WM_REINSTALL_HOOK)
                {
                    ReinstallHook();
                    continue;
                }
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            if (_hookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookId);
                _hookId = IntPtr.Zero;
            }
        }

        private IntPtr SetHook(LowLevelKeyboardProc proc)
        {
            using (var curProcess = System.Diagnostics.Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                if (curModule != null && curModule.ModuleName != null)
                {
                    IntPtr moduleHandle = GetModuleHandle(curModule.ModuleName);
                    IntPtr hook = SetWindowsHookEx(WH_KEYBOARD_LL, proc, moduleHandle, 0);
                    if (hook != IntPtr.Zero)
                    {
                        return hook;
                    }
                }
            }
            return SetWindowsHookEx(WH_KEYBOARD_LL, proc, IntPtr.Zero, 0);
        }

        public static bool IsBrightnessKey(uint vkCode, uint scanCode)
        {
            if (vkCode is 0x7A or 0x7B) // VK_F11, VK_F12
                return true;

            // Firmware usages overlap ordinary keyboard scan codes (1 is 0x02).
            // Only classify OEM/unknown virtual-key events as brightness usages.
            if (vkCode is not (0xFF or 0x00 or 0x08))
                return false;

            // Known brightness / backlight scancodes on Acer laptops
            // 0x6F / 0x70: Acer Nitro 5 (e.g. AN515-58) Compal EC extended E0 6F (down) / E0 70 (up)
            if (scanCode is 0x11 or 0x12 or 0x02 or 0x1A or 0x1B or 0x44 or 0x45 or
                0x57 or 0x58 or 0x6F or 0x70 or 0x78 or 0x07 or 0x79 or 0x7A or 0x7C or 0x7D or
                0x84 or 0x8B or 0x8C or 0xC4 or 0xC5)
            {
                return true;
            }

            return TryGetBrightnessDelta(vkCode, scanCode, out _);
        }

        /// <summary>True for the key the user taught the app as their Mode key.</summary>
        internal static bool IsLearnedModeKey(uint vkCode, uint scanCode)
        {
            int customSc = _customModeKeyScanCode;
            int customVk = _customModeKeyVkCode;
            if (customSc < 0 && customVk < 0)
                return false;
            return (customSc < 0 || scanCode == (uint)customSc) && (customVk < 0 || vkCode == (uint)customVk);
        }

        public static bool IsChassisModeKey(uint vkCode, uint scanCode)
        {
            if (IsLearnedModeKey(vkCode, scanCode))
                return true;

            // Acer Copilot firmware may expose this as the unknown 0x6E
            // keyboard usage. It is not the chassis/Turbo key.
            if (scanCode == 0x6E)
                return false;
            if (scanCode == SC_PREDATOR)
                return false;
            if (IsBrightnessKey(vkCode, scanCode))
                return false;
            if (scanCode == SC_MODE_KEY || scanCode == 0x6A || scanCode == 0x6B || scanCode == 0x7E)
                return true;
            return false;
        }

        public static bool TryGetBrightnessDelta(uint vkCode, uint scanCode, out int delta)
        {
            delta = 0;
            // Plain F11/F12 (vk 0x7A/0x7B) stay with the app. Fn+F11/F12 on this
            // EC arrive as the same scancodes with vk 0xFF/0x00/0x08, or as HID
            // keyboard-illum usages 0x7A/0x79.
            if (vkCode is not (0xFF or 0x00 or 0x08))
                return false;
            // 0x70: Acer Nitro 5 (AN515-58) Fn+F9 brightness down; 0x6F: Fn+F10 brightness up
            if (scanCode is 0x11 or 0x1A or 0x44 or 0x57 or 0x70 or 0x78 or 0x7A or 0x7D or 0x8B or 0xC5)
            {
                delta = -1;
                return true;
            }
            if (scanCode is 0x12 or 0x1B or 0x45 or 0x58 or 0x6F or 0x07 or 0x79 or 0x7C or 0x8C or 0xC4)
            {
                delta = 1;
                return true;
            }
            return false;
        }

        private static bool IsChassisModeKey(KBDLLHOOKSTRUCT hookStruct) =>
            IsChassisModeKey(hookStruct.vkCode, hookStruct.scanCode);

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                bool isKeyDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
                bool isKeyUp = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;

                if (isKeyDown || isKeyUp)
                {
                    var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    long nowMs = Environment.TickCount64;
                    if (isKeyDown)
                    {
                        try { NitroController.Helpers.KeyboardActivity.NoteKeyDown((int)hookStruct.vkCode); }
                        catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    }

                    // Key Learn capture: ignore standard typing/navigation keys (Enter, Escape, Space, Tab, Backspace).
                    if (isKeyDown && Volatile.Read(ref _keyLearnCallback) != null &&
                        hookStruct.vkCode is not (0x08 or 0x09 or 0x0D or 0x1B or 0x20))
                    {
                        var callback = Interlocked.Exchange(ref _keyLearnCallback, null);
                        if (callback != null)
                        {
                            int sc = (int)hookStruct.scanCode;
                            int vk = (int)hookStruct.vkCode;
                            LogInBackground($"TurboKey: Key Learn captured keyboard key sc=0x{sc:X2} vk=0x{vk:X2}.");
                            _learnedVkCode = hookStruct.vkCode;
                            _learnedScanCode = hookStruct.scanCode;
                            _learnedKey.Press(nowMs);
                            // The callback saves the settings file; Windows drops hooks that wait for a disk.
                            ThreadPool.QueueUserWorkItem(_ => SafeInvoke(() => callback(sc, vk)));
                            return (IntPtr)1;
                        }
                    }

                    // The press that taught the key must not also run it: swallow its repeats and its release.
                    if (_learnedKey.IsDown && hookStruct.vkCode == _learnedVkCode && hookStruct.scanCode == _learnedScanCode)
                    {
                        if (isKeyUp)
                        {
                            _learnedKey.Release();
                            return (IntPtr)1;
                        }
                        if (!_learnedKey.Press(nowMs))
                            return (IntPtr)1;
                        _learnedKey.Release();
                    }

                    if (hookStruct.vkCode is VK_LWIN or VK_RWIN && ShouldSwallowWinKey(hookStruct.vkCode, isKeyDown))
                        return (IntPtr)1;

                    // Lock-key OSD (Caps Lock, Num Lock, Scroll Lock, Insert) — never swallows keys.
                    if (LockKeyOsdEnabled && _onLockKeyToggled != null &&
                        hookStruct.vkCode is VK_CAPITAL or VK_NUMLOCK or VK_SCROLL or VK_INSERT)
                    {
                        HandleLockKeyEvent(hookStruct.vkCode, isKeyUp, nowMs);
                    }

                    // Media keys (Next/Prev/Stop/Play-Pause) — never swallows keys, wakes SMTC media flyout immediately.
                    if (isKeyDown && _onMediaKeyPressed != null &&
                        hookStruct.vkCode is VK_MEDIA_NEXT_TRACK or VK_MEDIA_PREV_TRACK or VK_MEDIA_STOP or VK_MEDIA_PLAY_PAUSE)
                    {
                        SafeInvoke(_onMediaKeyPressed);
                    }

                    // Fn function keys (Touchpad, Mic Mute) — never swallows keys.
                    if (isKeyDown && LockKeyOsdEnabled && _onFnFunctionKeyPressed != null)
                    {
                        if (hookStruct.vkCode == VK_F20 || (hookStruct.vkCode == 0xFF && hookStruct.scanCode == 0x0A))
                        {
                            SafeInvoke(() => _onFnFunctionKeyPressed(NitroController.Core.Input.FnFunctionKind.Microphone));
                        }
                        else if (hookStruct.vkCode is VK_F22 or VK_F23)
                        {
                            SafeInvoke(() => _onFnFunctionKeyPressed(NitroController.Core.Input.FnFunctionKind.Touchpad));
                        }
                        else if (hookStruct.vkCode == VK_F24)
                        {
                            bool ctrl = (GetAsyncKeyState((int)VK_CONTROL) & 0x8000) != 0;
                            bool win = ((GetAsyncKeyState((int)VK_LWIN) | GetAsyncKeyState((int)VK_RWIN)) & 0x8000) != 0;
                            if (ctrl && win)
                                SafeInvoke(() => _onFnFunctionKeyPressed(NitroController.Core.Input.FnFunctionKind.Touchpad));
                        }
                    }

                    // Configurable fallback global shortcut: Ctrl+Alt+P toggles Nitro-Controller on any keyboard.
                    if (GlobalToggleShortcutEnabled && hookStruct.vkCode == VK_P)
                    {
                        bool ctrl = (GetAsyncKeyState((int)VK_CONTROL) & 0x8000) != 0;
                        bool alt = (GetAsyncKeyState((int)VK_MENU) & 0x8000) != 0;
                        if (isKeyDown && ctrl && alt)
                        {
                            if (_globalToggleKey.Press(nowMs))
                                SafeInvoke(_onPredatorSensePressed);
                            return (IntPtr)1;
                        }
                        if (isKeyUp && _globalToggleKey.IsDown)
                        {
                            _globalToggleKey.Release();
                            return (IntPtr)1;
                        }
                    }

                    // G-Helper-style global mode-cycle shortcut: Ctrl+Shift+F5 works on any external keyboard.
                    if (GlobalModeCycleHotkeyEnabled && hookStruct.vkCode == VK_F5)
                    {
                        bool ctrl = (GetAsyncKeyState((int)VK_CONTROL) & 0x8000) != 0;
                        bool shift = (GetAsyncKeyState((int)VK_SHIFT) & 0x8000) != 0;
                        if (isKeyDown && ctrl && shift)
                        {
                            if (_globalModeCycleKey.Press(nowMs))
                                SafeInvoke(_onModeCycleHotkey);
                            return (IntPtr)1;
                        }
                        if (isKeyUp && _globalModeCycleKey.IsDown)
                        {
                            _globalModeCycleKey.Release();
                            return (IntPtr)1;
                        }
                    }

                    if (IsBrightnessKey(hookStruct.vkCode, hookStruct.scanCode) &&
                        !IsLearnedModeKey(hookStruct.vkCode, hookStruct.scanCode))
                    {
                        if (TryGetBrightnessDelta(hookStruct.vkCode, hookStruct.scanCode, out int brightnessDelta) &&
                            _onBrightnessDelta != null)
                        {
                            if (isKeyDown)
                            {
                                if (nowMs - _lastBrightnessKeyTicks >= 90)
                                {
                                    _lastBrightnessKeyTicks = nowMs;
                                    LogInBackground($"TurboKey: Fn brightness vk=0x{hookStruct.vkCode:X2} sc=0x{hookStruct.scanCode:X2} delta={brightnessDelta}");
                                    SafeInvoke(() => _onBrightnessDelta(brightnessDelta));
                                }
                            }
                            return (IntPtr)1;
                        }
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    if (IsChassisModeKey(hookStruct) && _onModeKeyPressed != null)
                    {
                        if (isKeyDown && _modeKey.Press(nowMs))
                        {
                            LogInBackground($"TurboKey: keyboard Mode/Turbo vk=0x{hookStruct.vkCode:X2} sc=0x{hookStruct.scanCode:X2} flags=0x{hookStruct.flags:X2}");
                            SafeInvoke(_onModeKeyPressed);
                        }
                        else if (isKeyUp)
                        {
                            _modeKey.Release();
                        }
                        return (IntPtr)1;
                    }

                    bool isPredatorKey = hookStruct.scanCode == SC_PREDATOR;
                    if (isPredatorKey)
                    {
                        if (isKeyDown)
                        {
                            if (_predatorKey.Press(nowMs))
                                ResetPredatorCombo();
                        }
                        else if (isKeyUp)
                        {
                            if (!_predatorUsedInCombo && !_suppressPredatorReleaseAction)
                                SafeInvoke(_onPredatorSensePressed);
                            _predatorKey.Release();
                            ResetPredatorCombo();
                        }
                        return (IntPtr)1;
                    }

                    // Predator key + number row (1-5) selects a performance mode directly
                    bool predatorHeld = _predatorKey.IsDownWithin(PredatorHoldLimitMs, nowMs);
                    if (predatorHeld && _onPredatorNumberPressed != null &&
                        ((hookStruct.vkCode >= 0x31 && hookStruct.vkCode <= 0x35) ||   // top-row 1-5
                         (hookStruct.vkCode >= 0x61 && hookStruct.vkCode <= 0x65)))    // numpad 1-5
                    {
                        int number = hookStruct.vkCode >= 0x61
                            ? (int)(hookStruct.vkCode - 0x60)
                            : (int)(hookStruct.vkCode - 0x30);

                        if (isKeyDown)
                        {
                            if (_activePredatorNumber != number)
                            {
                                _predatorUsedInCombo = true;
                                _suppressPredatorReleaseAction = true;
                                _activePredatorNumber = number;
                                SafeInvoke(() => _onPredatorNumberPressed(number));
                            }
                            _predatorKey.Press(nowMs); // Only the last key held repeats, so this one keeps the combo alive.
                            return (IntPtr)1;
                        }
                        if (_activePredatorNumber == number)
                        {
                            _activePredatorNumber = null;
                            return (IntPtr)1;
                        }
                        // Pressed before the Predator key: other apps saw it go down and must see it released.
                        return CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    // Predator key + R: triggers refresh rate cycle or overlay
                    if (predatorHeld && hookStruct.vkCode == 0x52 && (isKeyDown || _predatorRComboDown))
                    {
                        if (isKeyUp)
                        {
                            _predatorRComboDown = false;
                        }
                        else if (_onPredatorRPressed != null && !_predatorRComboDown)
                        {
                            _predatorRComboDown = true;
                            _predatorUsedInCombo = true;
                            _suppressPredatorReleaseAction = true;
                            SafeInvoke(_onPredatorRPressed);
                        }
                        if (isKeyDown) _predatorKey.Press(nowMs);
                        return (IntPtr)1;
                    }

                    if (isKeyDown && hookStruct.vkCode is 0x00 or 0xFF && _seenUnknownOemKeys.Count < 32)
                    {
                        ulong sig = ((ulong)hookStruct.vkCode << 32) | ((ulong)hookStruct.scanCode << 16) | hookStruct.flags;
                        if (_seenUnknownOemKeys.Add(sig))
                            LogInBackground($"TurboKey: unrecognized OEM key vk=0x{hookStruct.vkCode:X2} sc=0x{hookStruct.scanCode:X2} flags=0x{hookStruct.flags:X2}");
                    }

                    return CallNextHookEx(_hookId, nCode, wParam, lParam);
                }
            }
            return CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        /// <summary>
        /// A Win press and its release are treated alike, so switching the lock while Win is held
        /// never leaves other apps believing it is still down.
        /// </summary>
        private bool ShouldSwallowWinKey(uint vkCode, bool isKeyDown)
        {
            ref bool passedOn = ref _leftWinPassedOn;
            if (vkCode == VK_RWIN) passedOn = ref _rightWinPassedOn;

            bool swallow = WinKeyLocked && !passedOn;
            passedOn = isKeyDown && !swallow;
            return swallow;
        }

        private void HandleLockKeyEvent(uint vkCode, bool isKeyUp, long nowMs)
        {
            ref NitroController.Core.Input.HeldKey key = ref _capsLockKey;
            switch (vkCode)
            {
                case VK_CAPITAL: break;
                case VK_NUMLOCK: key = ref _numLockKey; break;
                case VK_SCROLL: key = ref _scrollLockKey; break;
                case VK_INSERT: key = ref _insertKey; break;
                default: return;
            }

            if (isKeyUp)
            {
                key.Release();
                return;
            }

            if (!key.Press(nowMs))
                return;

            bool ctrl = (GetAsyncKeyState((int)VK_CONTROL) & 0x8000) != 0;
            bool alt = (GetAsyncKeyState((int)VK_MENU) & 0x8000) != 0;
            bool shift = (GetAsyncKeyState((int)VK_SHIFT) & 0x8000) != 0;
            if (ctrl || alt || (vkCode == VK_INSERT && shift))
                return;

            int code = (int)vkCode;
            SafeInvoke(() => _onLockKeyToggled?.Invoke(code));
        }

        /// <summary>Writing the log can wait for the disk, and while the hook waits no key reaches any app.</summary>
        private static void LogInBackground(string message) =>
            ThreadPool.QueueUserWorkItem(static text => NitroController.AppLogger.Log(text), message, preferLocal: false);

        private static void SafeInvoke(Action? action)
        {
            try { action?.Invoke(); }
            catch (Exception ex) { NitroController.AppLogger.Error($"Keyboard shortcut callback failed: {ex}"); }
        }

        #region Win32 API Imports

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);

        private const uint WM_QUIT = 0x0012;
        private const uint WM_REINSTALL_HOOK = 0x8001; // WM_APP + 1

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public int x;
            public int y;
        }

        #endregion

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            Interlocked.Exchange(ref _keyLearnCallback, null);

            if (_hookThreadId != 0)
                PostThreadMessage(_hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);

            _hookThread?.Join(TimeSpan.FromSeconds(1));
            _hookReady.Dispose();
        }
    }
}
