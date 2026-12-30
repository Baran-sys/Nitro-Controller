using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace NitroController.Frontend.Services
{
    public sealed class TrayIconManager : IDisposable
    {
        private const int WM_USER = 0x0400;
        public const int WM_TRAY_CALLBACK = WM_USER + 2048;

        private const int NIM_ADD = 0x00000000;
        private const int NIM_MODIFY = 0x00000001;
        private const int NIM_DELETE = 0x00000002;
        private const int NIM_SETVERSION = 0x00000004;

        private const int NIF_MESSAGE = 0x00000001;
        private const int NIF_ICON = 0x00000002;
        private const int NIF_TIP = 0x00000004;
        private const int NIF_SHOWTIP = 0x00000080; // Version 4 shows no tooltip without it.
        private const int IconFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;

        private const int NOTIFYICON_VERSION_4 = 4;

        private const int AddRetryMs = 5000;
        private const uint MSGFLT_ALLOW = 1;

        private const uint TPM_RETURNCMD = 0x0100;
        private const uint TPM_RIGHTBUTTON = 0x0002;
        private const uint MF_STRING = 0x00000000;
        private const uint MF_GRAYED = 0x00000001; // dimmed and not clickable
        private const uint MF_CHECKED = 0x00000008;
        private const uint MF_POPUP = 0x00000010;
        private const uint MF_SEPARATOR = 0x00000800;
        private const uint MIIM_BITMAP = 0x00000080;
        private const uint DIB_RGB_COLORS = 0;
        private const uint DI_NORMAL = 0x0003;

        private const uint CMD_OPEN = 2001;
        private const uint CMD_QUIT = 2002;
        private const uint CMD_MODE_BASE = 2100; // + mode byte (0,1,4,5,6)
        private const uint CMD_FAN_AUTO = 2200;
        private const uint CMD_FAN_MAX = 2201;
        private const uint CMD_FAN_CUSTOM = 2202;
        private const uint CMD_BATTERY_LIMIT = 2300;
        private const uint CMD_ONETIME_FULL = 2301;
        private const uint CMD_OVERLAY = 2302;
        private const uint CMD_KEEP_AWAKE = 2303;
        private const uint CMD_KBD_OFF = 2304;
        private const uint CMD_WIN_LOCK = 2305;

        public sealed record TrayMenuSnapshot(
            IReadOnlyList<(byte Mode, string Label, bool IsSupported)> Modes,
            byte ActiveMode,
            string ActiveFanMode,
            bool IsBatteryLimitEnabled,
            bool IsOneTimeFullChargeActive,
            bool IsOverlayActive,
            bool IsKeepAwakeEnabled,
            bool IsRgbAvailable,
            bool IsKeyboardOff,
            bool IsWinKeyLocked);

        public sealed class TrayMenuCallbacks
        {
            public Func<TrayMenuSnapshot>? GetState { get; init; }
            public Action<byte>? OnSelectMode { get; init; }
            public Action<string>? OnSelectFanMode { get; init; }
            public Action? OnToggleBatteryLimit { get; init; }
            public Action? OnToggleOneTimeFullCharge { get; init; }
            public Action? OnToggleOverlay { get; init; }
            public Action? OnToggleKeepAwake { get; init; }
            public Action? OnToggleKeyboardOff { get; init; }
            public Action? OnToggleWinKeyLock { get; init; }
        }

        private const int IMAGE_ICON = 1;
        private const uint LR_LOADFROMFILE = 0x00000010;
        private const int IDI_APPLICATION = 32512;
        private const int SM_CXSMICON = 49;
        private const int SM_CYSMICON = 50;

        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const int OBJID_WINDOW = 0;

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin,
            uint eventMax,
            IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc,
            uint idProcess,
            uint idThread,
            uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public int uID;
            public int uFlags;
            public int uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szTip;
            public int dwState;
            public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string szInfo;
            public int uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string szInfoTitle;
            public int dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MENUITEMINFO
        {
            public uint cbSize;
            public uint fMask;
            public uint fType;
            public uint fState;
            public uint wID;
            public IntPtr hSubMenu;
            public IntPtr hbmpChecked;
            public IntPtr hbmpUnchecked;
            public UIntPtr dwItemData;
            public IntPtr dwTypeData;
            public uint cch;
            public IntPtr hbmpItem;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadImage(IntPtr hinst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern uint ExtractIconEx(string szFileName, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

        [DllImport("user32.dll")]
        private static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern uint RegisterWindowMessage(string lpString);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint message, uint action, IntPtr pChangeFilterStruct);

        [DllImport("user32.dll")]
        private static extern IntPtr CreatePopupMenu();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool AppendMenu(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string lpNewItem);

        [DllImport("user32.dll")]
        private static extern bool SetMenuItemInfo(IntPtr hMenu, uint item, bool fByPosition, ref MENUITEMINFO lpmii);

        [DllImport("user32.dll")]
        private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll")]
        private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lpTPMParams);

        [DllImport("user32.dll")]
        private static extern bool DestroyMenu(IntPtr hMenu);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("uxtheme.dll", EntryPoint = "#135", SetLastError = true)]
        private static extern int SetPreferredAppMode(int appMode);

        [DllImport("uxtheme.dll", EntryPoint = "#136")]
        private static extern void FlushMenuThemes();

        internal static void ApplyMenuTheme(bool isLight)
        {
            try
            {
                SetPreferredAppMode(isLight ? 3 : 2); // ForceLight / ForceDark, matching the app rather than Windows.
                FlushMenuThemes();
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        private readonly object _sync = new();
        private readonly IntPtr _hWnd;
        private readonly Action _onOpen;
        private readonly Action _onQuit;
        private TrayMenuCallbacks? _menuCallbacks;
        private string _liveTooltip = "Nitro-Controller";
        private readonly uint _taskbarCreatedMsg;
        private NOTIFYICONDATA _nid;
        private IntPtr _hIcon = IntPtr.Zero;
        private IntPtr _dynamicTempIcon = IntPtr.Zero;
        private int? _lastRenderedCpuTemp;
        private bool _showCpuTempIcon;
        private bool _isCreated = false;
        private bool _usesVersion4;
        private long _lastAddAttemptMs;
        private bool _isVisible = true;
        private bool _disposed = false;

        public TrayIconManager(IntPtr hWnd, Action onOpen, Action onQuit, bool initiallyVisible = true)
        {
            _hWnd = hWnd;
            _onOpen = onOpen;
            _onQuit = onQuit;
            _isVisible = initiallyVisible;
            _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
            // The app runs as administrator and Explorer does not. Windows blocks this message between the two
            // unless it is allowed here, and the icon stayed gone after Explorer restarted.
            if (hWnd != IntPtr.Zero && _taskbarCreatedMsg != 0)
                ChangeWindowMessageFilterEx(hWnd, _taskbarCreatedMsg, MSGFLT_ALLOW, IntPtr.Zero);

            ApplyMenuTheme(ThemeManager.IsLightTheme);

            InitTrayIcon();
        }

        private void InitTrayIcon()
        {
            _hIcon = LoadAppIcon();

            _nid = new NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
                hWnd = _hWnd,
                uID = 1001,
                uFlags = IconFlags,
                uCallbackMessage = WM_TRAY_CALLBACK,
                hIcon = _hIcon,
                szTip = "Nitro-Controller"
            };

            if (_isVisible)
                AddIconLocked();
        }

        private void AddIconLocked()
        {
            _lastAddAttemptMs = Environment.TickCount64;
            _nid.uFlags = IconFlags;
            // Adding fails when the icon is still there: Windows also announces a new taskbar after a scale change.
            _isCreated = Shell_NotifyIcon(NIM_ADD, ref _nid) || Shell_NotifyIcon(NIM_MODIFY, ref _nid);
            if (!_isCreated) return;
            _nid.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
            _usesVersion4 = Shell_NotifyIcon(NIM_SETVERSION, ref _nid);
        }

        /// <summary>Right after sign-in the taskbar can be too busy to take the icon.</summary>
        private void RetryAddLocked()
        {
            if (!_isCreated && _isVisible && Environment.TickCount64 - _lastAddAttemptMs >= AddRetryMs)
                AddIconLocked();
        }

        private void ModifyIconLocked()
        {
            if (_isCreated)
                Shell_NotifyIcon(NIM_MODIFY, ref _nid);
        }

        public void SetMenuCallbacks(TrayMenuCallbacks? callbacks)
        {
            lock (_sync) _menuCallbacks = callbacks;
        }

        public void UpdateLiveTooltip(string? modeName, int? cpuTempC, int? gpuTempC, int? cpuRpm)
        {
            var parts = new System.Collections.Generic.List<string>(5) { "Nitro-Controller" };
            if (!string.IsNullOrWhiteSpace(modeName)) parts.Add(modeName);
            if (cpuTempC is >= 0 and <= 125) parts.Add($"CPU {cpuTempC}°C");
            if (gpuTempC is > 0 and <= 125) parts.Add($"GPU {gpuTempC}°C");
            if (cpuRpm is >= 0 and <= 9500) parts.Add($"{cpuRpm} RPM");
            string tip = string.Join(" • ", parts);
            if (tip.Length > 127) tip = tip[..127];

            lock (_sync)
            {
                if (_disposed) return;
                RetryAddLocked();
                if (string.Equals(_liveTooltip, tip, StringComparison.Ordinal)) return;
                _liveTooltip = tip;
                _nid.szTip = tip;
                ModifyIconLocked();
            }
        }

        public void SetShowCpuTemperature(bool enabled, int? currentTempC = null)
        {
            lock (_sync)
            {
                if (_disposed) return;
                _showCpuTempIcon = enabled;
                if (!enabled)
                {
                    _lastRenderedCpuTemp = null;
                    RestoreLogoIconLocked();
                    return;
                }
                UpdateCpuTemperatureLocked(currentTempC);
            }
        }

        public void UpdateCpuTemperature(int? cpuTempC)
        {
            lock (_sync)
            {
                UpdateCpuTemperatureLocked(cpuTempC);
            }
        }

        private void UpdateCpuTemperatureLocked(int? cpuTempC)
        {
            if (_disposed || !_isCreated || !_showCpuTempIcon)
                return;

            if (cpuTempC is not int temp || temp is < 0 or > 125)
            {
                if (_lastRenderedCpuTemp.HasValue)
                {
                    _lastRenderedCpuTemp = null;
                    RestoreLogoIconLocked();
                }
                return;
            }

            if (_lastRenderedCpuTemp == temp)
                return;

            IntPtr newIcon = CreateTemperatureIcon(temp);
            if (newIcon == IntPtr.Zero)
                return;

            IntPtr oldDynamic = _dynamicTempIcon;
            _dynamicTempIcon = newIcon;
            _lastRenderedCpuTemp = temp;

            _nid.hIcon = newIcon;
            _nid.szTip = string.IsNullOrWhiteSpace(_liveTooltip) || _liveTooltip == "Nitro-Controller"
                ? $"Nitro-Controller • CPU {temp}°C"
                : _liveTooltip;
            ModifyIconLocked();

            if (oldDynamic != IntPtr.Zero)
                DestroyIcon(oldDynamic);
        }

        private void RestoreLogoIconLocked()
        {
            IntPtr oldDynamic = _dynamicTempIcon;
            _dynamicTempIcon = IntPtr.Zero;
            // Also while the icon is hidden, or it would come back with the number icon destroyed below.
            _nid.hIcon = _hIcon;
            _nid.szTip = _liveTooltip;
            ModifyIconLocked();
            if (oldDynamic != IntPtr.Zero)
                DestroyIcon(oldDynamic);
        }

        private static IntPtr CreateTemperatureIcon(int tempC)
        {
            try
            {
                string label = Math.Clamp(tempC, 0, 99).ToString();
                var textColor = tempC >= 83
                    ? System.Drawing.Color.FromArgb(255, 82, 82)
                    : tempC >= 68
                        ? System.Drawing.Color.FromArgb(255, 196, 54)
                        : System.Drawing.Color.FromArgb(245, 250, 255);

                // Render at native taskbar small-icon DPI size (minimum 32x32) so Windows never upscales a blurry 16x16 bitmap.
                int size = Math.Max(32, Math.Max(GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON)));
                using var bmp = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using var g = System.Drawing.Graphics.FromImage(bmp);
                g.Clear(System.Drawing.Color.Transparent);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

                // Bold tall font filling ~80% of icon height for instant readability on both dark and light taskbars.
                float fontSize = size * (label.Length >= 2 ? 0.68f : 0.78f);
                using var font = new System.Drawing.Font("Bahnschrift", fontSize, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
                using var sf = new System.Drawing.StringFormat(System.Drawing.StringFormatFlags.NoWrap | System.Drawing.StringFormatFlags.NoClip)
                {
                    Alignment = System.Drawing.StringAlignment.Center,
                    LineAlignment = System.Drawing.StringAlignment.Center
                };

                var rect = new System.Drawing.RectangleF(-size * 0.06f, size * 0.04f, size * 1.12f, size * 0.96f);

                // Crisp 1px dark contrast halo so text stays razor-sharp over any taskbar color/wallpaper.
                float outline = Math.Max(1.0f, size / 24.0f);
                using var shadowBrush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(230, 10, 12, 16));
                g.DrawString(label, font, shadowBrush, new System.Drawing.RectangleF(rect.X - outline, rect.Y, rect.Width, rect.Height), sf);
                g.DrawString(label, font, shadowBrush, new System.Drawing.RectangleF(rect.X + outline, rect.Y, rect.Width, rect.Height), sf);
                g.DrawString(label, font, shadowBrush, new System.Drawing.RectangleF(rect.X, rect.Y - outline, rect.Width, rect.Height), sf);
                g.DrawString(label, font, shadowBrush, new System.Drawing.RectangleF(rect.X, rect.Y + outline, rect.Width, rect.Height), sf);

                using var textBrush = new System.Drawing.SolidBrush(textColor);
                g.DrawString(label, font, textBrush, rect, sf);
                return bmp.GetHicon();
            }
            catch
            {
                return IntPtr.Zero;
            }
        }

        public void SetVisible(bool visible)
        {
            lock (_sync)
            {
                if (_disposed || _isVisible == visible)
                    return;

                _isVisible = visible;
                if (visible)
                {
                    if (!_isCreated)
                        AddIconLocked();
                }
                else if (_isCreated)
                {
                    Shell_NotifyIcon(NIM_DELETE, ref _nid);
                    _isCreated = false;
                }
            }
        }

        private static IntPtr LoadAppIcon()
        {
            try
            {
                string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appicon.ico");
                if (File.Exists(iconPath))
                {
                    IntPtr h = LoadImage(IntPtr.Zero, iconPath, IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_LOADFROMFILE);
                    if (h != IntPtr.Zero) return h;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            try
            {
                string? exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exePath))
                {
                    ExtractIconEx(exePath, 0, out IntPtr hLarge, out IntPtr hSmall, 1);
                    if (hLarge != IntPtr.Zero) DestroyIcon(hLarge);
                    if (hSmall != IntPtr.Zero) return hSmall;
                }
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }

            return LoadIcon(IntPtr.Zero, (IntPtr)IDI_APPLICATION);
        }

        public IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (_disposed) return IntPtr.Zero;

            if (_taskbarCreatedMsg != 0 && msg == (int)_taskbarCreatedMsg)
            {
                lock (_sync)
                {
                    if (_isVisible)
                        AddIconLocked();
                }
                handled = true;
                return IntPtr.Zero;
            }

            if (msg == WM_TRAY_CALLBACK)
            {
                uint evt = (uint)(lParam.ToInt64() & 0xFFFF);
                switch (TrayMessages.Read(evt, _usesVersion4))
                {
                    case TrayAction.Open:
                        _onOpen?.Invoke();
                        handled = true;
                        break;
                    case TrayAction.ShowMenu:
                        // From the keyboard the pointer can be anywhere, so the menu opens at the icon.
                        ShowContextMenu(hwnd, _usesVersion4 ? TrayMessages.Anchor(wParam) : null);
                        handled = true;
                        break;
                }
            }

            return IntPtr.Zero;
        }

        private static IntPtr CreateAlphaMenuBitmap(IntPtr icon)
        {
            const int size = 16;
            var bitmapInfo = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = size,
                    biHeight = -size,
                    biPlanes = 1,
                    biBitCount = 32
                }
            };

            IntPtr bitmap = CreateDIBSection(IntPtr.Zero, ref bitmapInfo, DIB_RGB_COLORS, out IntPtr bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero) return IntPtr.Zero;

            Marshal.Copy(new byte[size * size * 4], 0, bits, size * size * 4);
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero)
            {
                DeleteObject(bitmap);
                return IntPtr.Zero;
            }

            IntPtr previous = SelectObject(dc, bitmap);
            bool drawn = DrawIconEx(dc, 0, 0, icon, size, size, 0, IntPtr.Zero, DI_NORMAL);
            SelectObject(dc, previous);
            DeleteDC(dc);

            if (!drawn)
            {
                DeleteObject(bitmap);
                return IntPtr.Zero;
            }

            return bitmap;
        }

        private void ShowContextMenu(IntPtr hwnd, (int X, int Y)? anchor)
        {
            ApplyMenuTheme(ThemeManager.IsLightTheme);
            GetCursorPos(out POINT pt);
            if (anchor is { } icon) pt = new POINT { x = icon.X, y = icon.Y };
            SetForegroundWindow(hwnd);

            IntPtr hMenu = CreatePopupMenu();
            if (hMenu == IntPtr.Zero) return;

            TrayMenuCallbacks? callbacks;
            lock (_sync) callbacks = _menuCallbacks;
            TrayMenuSnapshot? state = null;
            try { state = callbacks?.GetState?.Invoke(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }

            AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_OPEN, "Nitro-Controller");
            AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);

            IntPtr hFanSubMenu = IntPtr.Zero;
            if (state is not null)
            {
                foreach (var (mode, label, supported) in state.Modes)
                {
                    uint flags = MF_STRING | (state.ActiveMode == mode ? MF_CHECKED : 0) | (supported ? 0 : MF_GRAYED);
                    AppendMenu(hMenu, flags, (UIntPtr)(CMD_MODE_BASE + mode), label);
                }
                AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);

                hFanSubMenu = CreatePopupMenu();
                if (hFanSubMenu != IntPtr.Zero)
                {
                    AppendMenu(hFanSubMenu, MF_STRING | (state.ActiveFanMode == "Auto" ? MF_CHECKED : 0),
                        (UIntPtr)CMD_FAN_AUTO, LocalizationService.Translate("Auto"));
                    AppendMenu(hFanSubMenu, MF_STRING | (state.ActiveFanMode == "Max" ? MF_CHECKED : 0),
                        (UIntPtr)CMD_FAN_MAX, LocalizationService.Translate("Max"));
                    AppendMenu(hFanSubMenu, MF_STRING | (state.ActiveFanMode == "Custom" ? MF_CHECKED : 0),
                        (UIntPtr)CMD_FAN_CUSTOM, LocalizationService.Translate("Custom"));
                    AppendMenu(hMenu, MF_POPUP, (UIntPtr)(ulong)hFanSubMenu.ToInt64(), LocalizationService.Translate("Fans"));
                }

                AppendMenu(hMenu, MF_STRING | (state.IsBatteryLimitEnabled ? MF_CHECKED : 0),
                    (UIntPtr)CMD_BATTERY_LIMIT, $"{LocalizationService.Translate("Battery Limit")} (80%)");
                if (state.IsBatteryLimitEnabled || state.IsOneTimeFullChargeActive)
                {
                    AppendMenu(hMenu, MF_STRING | (state.IsOneTimeFullChargeActive ? MF_CHECKED : 0),
                        (UIntPtr)CMD_ONETIME_FULL, LocalizationService.Translate("One-Time 100% Charge"));
                }
                AppendMenu(hMenu, MF_STRING | (state.IsOverlayActive ? MF_CHECKED : 0),
                    (UIntPtr)CMD_OVERLAY, LocalizationService.Translate("Overlay"));
                AppendMenu(hMenu, MF_STRING | (state.IsKeepAwakeEnabled ? MF_CHECKED : 0),
                    (UIntPtr)CMD_KEEP_AWAKE, LocalizationService.Translate("Keep Awake"));
                AppendMenu(hMenu, MF_STRING | (state.IsKeyboardOff ? MF_CHECKED : 0) | (state.IsRgbAvailable ? 0 : MF_GRAYED),
                    (UIntPtr)CMD_KBD_OFF, LocalizationService.Translate("Keyboard Backlight Off"));
                AppendMenu(hMenu, MF_STRING | (state.IsWinKeyLocked ? MF_CHECKED : 0),
                    (UIntPtr)CMD_WIN_LOCK, LocalizationService.Translate("Win Key Lock"));
                AppendMenu(hMenu, MF_SEPARATOR, UIntPtr.Zero, string.Empty);
            }

            AppendMenu(hMenu, MF_STRING, (UIntPtr)CMD_QUIT, LocalizationService.Translate("Quit"));

            IntPtr menuBitmap = _hIcon != IntPtr.Zero ? CreateAlphaMenuBitmap(_hIcon) : IntPtr.Zero;
            if (menuBitmap != IntPtr.Zero)
            {
                var menuItem = new MENUITEMINFO
                {
                    cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                    fMask = MIIM_BITMAP,
                    hbmpItem = menuBitmap
                };
                SetMenuItemInfo(hMenu, CMD_OPEN, false, ref menuItem);
            }

            uint cmd;
            IntPtr menuHook = IntPtr.Zero;
            WinEventDelegate? menuHookProc = null;
            if (ThemeManager.IsGlassEffectEnabled)
            {
                bool isLight = ThemeManager.IsLightTheme;
                GlassBackdropMode mode = ThemeManager.GlassBackdropMode;
                int opacity = ThemeManager.GlassOpacityPercent;
                menuHookProc = (_, _, menuHwnd, idObject, _, _, _) =>
                {
                    if (idObject != OBJID_WINDOW || menuHwnd == IntPtr.Zero)
                        return;

                    var className = new System.Text.StringBuilder(32);
                    if (GetClassName(menuHwnd, className, className.Capacity) > 0 &&
                        string.Equals(className.ToString(), "#32768", StringComparison.Ordinal))
                    {
                        WindowSystemShadow.ApplyNativeMenuBackdrop(menuHwnd, glass: true, isLight, mode, opacity);
                    }
                };
                menuHook = SetWinEventHook(
                    EVENT_OBJECT_SHOW,
                    EVENT_OBJECT_SHOW,
                    IntPtr.Zero,
                    menuHookProc,
                    (uint)Environment.ProcessId,
                    GetCurrentThreadId(),
                    WINEVENT_OUTOFCONTEXT);
            }

            try
            {
                cmd = TrackPopupMenuEx(hMenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, pt.x, pt.y, hwnd, IntPtr.Zero);
            }
            finally
            {
                if (menuHook != IntPtr.Zero)
                    UnhookWinEvent(menuHook);
                GC.KeepAlive(menuHookProc);
                DestroyMenu(hMenu); // Automatically destroys attached submenus.
                if (menuBitmap != IntPtr.Zero) DeleteObject(menuBitmap);
                PostMessage(hwnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);
            }

            if (cmd == CMD_OPEN) _onOpen?.Invoke();
            else if (cmd == CMD_QUIT) _onQuit?.Invoke();
            else if (cmd >= CMD_MODE_BASE && cmd <= CMD_MODE_BASE + 10) callbacks?.OnSelectMode?.Invoke((byte)(cmd - CMD_MODE_BASE));
            else if (cmd == CMD_FAN_AUTO) callbacks?.OnSelectFanMode?.Invoke("Auto");
            else if (cmd == CMD_FAN_MAX) callbacks?.OnSelectFanMode?.Invoke("Max");
            else if (cmd == CMD_FAN_CUSTOM) callbacks?.OnSelectFanMode?.Invoke("Custom");
            else if (cmd == CMD_BATTERY_LIMIT) callbacks?.OnToggleBatteryLimit?.Invoke();
            else if (cmd == CMD_ONETIME_FULL) callbacks?.OnToggleOneTimeFullCharge?.Invoke();
            else if (cmd == CMD_OVERLAY) callbacks?.OnToggleOverlay?.Invoke();
            else if (cmd == CMD_KEEP_AWAKE) callbacks?.OnToggleKeepAwake?.Invoke();
            else if (cmd == CMD_KBD_OFF) callbacks?.OnToggleKeyboardOff?.Invoke();
            else if (cmd == CMD_WIN_LOCK) callbacks?.OnToggleWinKeyLock?.Invoke();
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;

                if (_isCreated)
                {
                    Shell_NotifyIcon(NIM_DELETE, ref _nid);
                    _isCreated = false;
                }

                if (_dynamicTempIcon != IntPtr.Zero)
                {
                    DestroyIcon(_dynamicTempIcon);
                    _dynamicTempIcon = IntPtr.Zero;
                }

                if (_hIcon != IntPtr.Zero)
                {
                    DestroyIcon(_hIcon);
                    _hIcon = IntPtr.Zero;
                }
            }
        }
    }
}
