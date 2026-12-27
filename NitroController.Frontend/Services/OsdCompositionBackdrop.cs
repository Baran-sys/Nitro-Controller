using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace NitroController.Frontend.Services;

/// <summary>
/// Renders a true borderless, anti-aliased rounded-pill backdrop with live Windows 11
/// <c>Windows.UI.Composition.Compositor.CreateHostBackdropBrush()</c> on a dedicated
/// <c>WS_EX_NOREDIRECTIONBITMAP</c> HWND — zero WinUI 3 / Windows App SDK bloat,
/// 100% single-file compatible, zero black DWM frame, and exact 14px pill corners.
/// </summary>
internal sealed class OsdCompositionBackdrop : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExNoRedirectionBitmap = 0x00200000;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpHideWindow = 0x0080;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private static readonly IntPtr HwndTopmost = new(-1);

    private static Guid IidCompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");
    private static Guid IidCompositor = new("B403CA50-7F8C-4E83-985F-CC45060036D8");
    private static Guid IidCompositor3 = new("C9DD8EF0-6EB1-4E3C-A658-675D9C64D4AB");
    private static Guid IidCompositor5 = new("48EA31AD-7FCD-4076-A79C-90CC4B852C9B");
    private static Guid IidCompositor6 = new("7A38B2BD-CEC8-4EEB-830F-D8D07AEDEBC3");
    private static Guid IidCompositionTarget = new("A1BEA8BA-D726-4663-8129-6B5E7927FFA6");
    private static Guid IidVisual = new("117E202D-A859-4C89-873B-C2AA566788E3");
    private static Guid IidContainerVisual = new("02F6BC74-ED20-4773-AFE6-D49B4A93DB32");
    private static Guid IidVisualCollection = new("8B745505-FD3E-4A98-84A8-E949468C6BCB");
    private static Guid IidSpriteVisual = new("08E05581-1AD1-4F97-9757-402D76E4233B");
    private static Guid IidRoundedRectGeometry = new("8770C822-1D50-4B8B-B013-7C9A0E46935F");
    private static Guid IidColorBrush = new("2B264C5E-BF35-4831-8642-CF70C20FFF2F");
    private static Guid IidEffectFactory = new("BE5624AF-BA7E-4510-9850-41C0B4FF74DF");
    private static Guid IidEffectBrush = new("BF7F795E-83CC-44BF-A447-3E3C071789EC");
    private static Guid IidEffectSourceParameterFactory = new("B3D9F276-ABA3-4724-ACF3-D0397464DB1C");
    private static Guid IidPropertyValueStatics = new("629BDBC8-D932-4FF4-96B9-8D96C5C1E858");
    private static Guid IidGraphicsEffect = new("CB51C0CE-8FE6-4636-B202-861FAA07D8F3");
    private static readonly Guid ClsidD2D1GaussianBlur = new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");

    private static bool _windowClassRegistered;
    private const string BackdropClassName = "NitroControllerOsdCompositionBackdrop";
    private static readonly WndProcDelegate DefWndProcDelegate = DefWindowProc;

    private IntPtr _hwnd;
    private IntPtr _dispatcherQueueController;
    private IntPtr _compositor;
    private IntPtr _target;
    private IntPtr _rootVisual;
    private IntPtr _backdropVisual;
    private IntPtr _tintVisual;
    private IntPtr _tintBrush;
    private IntPtr _roundedGeometry;
    private IntPtr _geometricClip;
    private float _lastWidthPx;
    private float _lastHeightPx;
    private bool _initialized;
    private bool _disposed;

    public bool IsSupported => _initialized && !_disposed && _hwnd != IntPtr.Zero;

    public bool EnsureInitialized()
    {
        if (_disposed) return false;
        if (_initialized) return true;

        // A failed step leaves a window and COM objects behind, and every later notification tries again.
        bool ready = TryInitialize();
        if (!ready) ReleaseResources();
        return ready;
    }

    private bool TryInitialize()
    {
        try
        {
            if (!EnsureWindowClass())
                return false;

            _hwnd = CreateWindowEx(
                WsExNoRedirectionBitmap | WsExTopmost | WsExToolWindow | WsExNoActivate | WsExTransparent,
                BackdropClassName,
                string.Empty,
                WsPopup,
                0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (_hwnd == IntPtr.Zero)
                return false;

            // Enable ACCENT_ENABLE_HOSTBACKDROP (5) so DWM feeds the live desktop behind this
            // non-UWP Win32 WS_EX_NOREDIRECTIONBITMAP HWND into Windows.UI.Composition HostBackdropBrush!
            EnableHostBackdropPolicy(_hwnd);

            // Ensure a Windows.System.DispatcherQueue exists on the WPF UI thread.
            var dqOptions = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                threadType = 2,    // DQTYPE_THREAD_CURRENT
                apartmentType = 2  // DQTAT_COM_STA
            };
            _ = CreateDispatcherQueueController(dqOptions, out _dispatcherQueueController);

            const string compositorClass = "Windows.UI.Composition.Compositor";
            if (WindowsCreateString(compositorClass, compositorClass.Length, out IntPtr hstr) != 0)
                return false;

            int hrAct;
            try
            {
                hrAct = RoActivateInstance(hstr, out _compositor);
            }
            finally
            {
                _ = WindowsDeleteString(hstr);
            }
            if (hrAct != 0 || _compositor == IntPtr.Zero)
                return false;

            IntPtr pDesk = IntPtr.Zero, pComp = IntPtr.Zero, pComp3 = IntPtr.Zero, pComp5 = IntPtr.Zero, pComp6 = IntPtr.Zero;
            if (!TryQi(_compositor, ref IidCompositorDesktopInterop, out pDesk) ||
                !TryQi(_compositor, ref IidCompositor, out pComp) ||
                !TryQi(_compositor, ref IidCompositor3, out pComp3) ||
                !TryQi(_compositor, ref IidCompositor5, out pComp5) ||
                !TryQi(_compositor, ref IidCompositor6, out pComp6))
            {
                SafeRelease(ref pDesk);
                SafeRelease(ref pComp);
                SafeRelease(ref pComp3);
                SafeRelease(ref pComp5);
                SafeRelease(ref pComp6);
                return false;
            }

            try
            {
                // DesktopWindowTarget -> Root ContainerVisual
                int hrTarget = Call<CreateDesktopWindowTargetFn>(pDesk, 3)(pDesk, _hwnd, true, out _target);
                if (hrTarget != 0 || _target == IntPtr.Zero)
                    return false;

                if (Call<CreateOutPtrFn>(pComp, 9)(pComp, out _rootVisual) != 0 || _rootVisual == IntPtr.Zero)
                    return false;

                if (TryQi(_target, ref IidCompositionTarget, out IntPtr pTargetItf))
                {
                    try { _ = Call<PutPtrFn>(pTargetItf, 7)(pTargetItf, _rootVisual); }
                    finally { SafeRelease(ref pTargetItf); }
                }

                // Rounded rectangle geometry + geometric clip
                if (Call<CreateOutPtrFn>(pComp5, 20)(pComp5, out _roundedGeometry) != 0 || _roundedGeometry == IntPtr.Zero)
                    return false;
                if (Call<CreateFromPtrFn>(pComp6, 7)(pComp6, _roundedGeometry, out _geometricClip) != 0 || _geometricClip == IntPtr.Zero)
                    return false;

                // Layer 1: HostBackdropBrush -> D2D1 GaussianBlurEffect (sigma=18, Hard border) clipped to 14px pill
                if (Call<CreateOutPtrFn>(pComp, 22)(pComp, out _backdropVisual) != 0 || _backdropVisual == IntPtr.Zero)
                    return false;
                if (Call<CreateOutPtrFn>(pComp3, 6)(pComp3, out IntPtr hostBackdropBrush) != 0 || hostBackdropBrush == IntPtr.Zero)
                    return false;
                try
                {
                    IntPtr blurBrush = TryCreateBlurredHostBackdropBrush(pComp, hostBackdropBrush);
                    if (blurBrush != IntPtr.Zero)
                    {
                        try
                        {
                            SetSpriteBrush(_backdropVisual, blurBrush);
                            SetVisualClip(_backdropVisual, _geometricClip);
                        }
                        finally
                        {
                            SafeRelease(ref blurBrush);
                        }
                    }
                    else
                    {
                        SetSpriteBrush(_backdropVisual, hostBackdropBrush);
                        SetVisualClip(_backdropVisual, _geometricClip);
                    }
                }
                finally
                {
                    SafeRelease(ref hostBackdropBrush);
                }

                // Layer 2: Subtle frosted tint brush clipped to the same 14px pill
                if (Call<CreateOutPtrFn>(pComp, 22)(pComp, out _tintVisual) != 0 || _tintVisual == IntPtr.Zero)
                    return false;
                var initialColor = new WinRtColor { A = 0x36, R = 0x10, G = 0x10, B = 0x14 };
                if (Call<CreateColorBrushFn>(pComp, 8)(pComp, initialColor, out _tintBrush) != 0 || _tintBrush == IntPtr.Zero)
                    return false;
                SetSpriteBrush(_tintVisual, _tintBrush);
                SetVisualClip(_tintVisual, _geometricClip);

                // Attach both SpriteVisuals to rootVisual.Children
                if (TryQi(_rootVisual, ref IidContainerVisual, out IntPtr pContainer))
                {
                    try
                    {
                        if (Call<CreateOutPtrFn>(pContainer, 6)(pContainer, out IntPtr pChildren) == 0 && pChildren != IntPtr.Zero)
                        {
                            try
                            {
                                if (TryQi(pChildren, ref IidVisualCollection, out IntPtr pColl))
                                {
                                    try
                                    {
                                        _ = Call<PutPtrFn>(pColl, 9)(pColl, _backdropVisual); // InsertAtTop
                                        _ = Call<PutPtrFn>(pColl, 9)(pColl, _tintVisual);     // InsertAtTop
                                    }
                                    finally { SafeRelease(ref pColl); }
                                }
                            }
                            finally { SafeRelease(ref pChildren); }
                        }
                    }
                    finally { SafeRelease(ref pContainer); }
                }

                _initialized = true;
                return true;
            }
            finally
            {
                SafeRelease(ref pDesk);
                SafeRelease(ref pComp);
                SafeRelease(ref pComp3);
                SafeRelease(ref pComp5);
                SafeRelease(ref pComp6);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"OsdCompositionBackdrop init failed: {ex.Message}");
            return false;
        }
    }

    public void ShowAt(int physX, int physY, int physWidth, int physHeight, float cornerRadiusPx, bool isLight, IntPtr overlayHwnd, byte? darkTintAlphaOverride = null)
    {
        if (!EnsureInitialized() || physWidth <= 0 || physHeight <= 0)
            return;

        try
        {
            var size = new Vector2(physWidth, physHeight);
            var radius = new Vector2(cornerRadiusPx, cornerRadiusPx);

            if (TryQi(_roundedGeometry, ref IidRoundedRectGeometry, out IntPtr pGeo))
            {
                try
                {
                    _ = Call<PutVector2Fn>(pGeo, 7)(pGeo, radius); // put_CornerRadius
                    _ = Call<PutVector2Fn>(pGeo, 11)(pGeo, size);  // put_Size
                }
                finally { SafeRelease(ref pGeo); }
            }

            SetVisualSize(_rootVisual, size);
            SetVisualSize(_backdropVisual, size);
            SetVisualSize(_tintVisual, size);
            _lastWidthPx = physWidth;
            _lastHeightPx = physHeight;

            if (_tintBrush != IntPtr.Zero && TryQi(_tintBrush, ref IidColorBrush, out IntPtr pBrush))
            {
                try
                {
                    // Gentle frosted tint: over white PDF turns soft frosted gray; over dark wallpaper stays deep obsidian.
                    byte darkAlpha = darkTintAlphaOverride ?? 0x3A;
                    var tint = isLight
                        ? new WinRtColor { A = 0x48, R = 0xF5, G = 0xF6, B = 0xF8 }
                        : new WinRtColor { A = darkAlpha, R = 0x14, G = 0x14, B = 0x18 };
                    _ = Call<PutColorFn>(pBrush, 7)(pBrush, tint);
                }
                finally { SafeRelease(ref pBrush); }
            }

            // Place directly beneath overlayHwnd (or HWND_TOPMOST if overlayHwnd is zero) so WPF content stays on top.
            IntPtr insertAfter = overlayHwnd != IntPtr.Zero ? overlayHwnd : HwndTopmost;
            _ = SetWindowPos(_hwnd, insertAfter, physX, physY, physWidth, physHeight, SwpNoActivate | SwpShowWindow);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"OsdCompositionBackdrop ShowAt failed: {ex.Message}");
        }
    }

    public void SetPresentation(float opacity, float offsetXPx = 0f, float offsetYPx = 0f, float scale = 1f)
    {
        if (!_initialized || _disposed || _rootVisual == IntPtr.Zero)
            return;

        if (TryQi(_rootVisual, ref IidVisual, out IntPtr pVis))
        {
            try
            {
                float clampedOpacity = Math.Clamp(opacity, 0f, 1f);
                float clampedScale = Math.Clamp(scale, 0.5f, 1.5f);
                var center = new Vector3(_lastWidthPx * 0.5f, _lastHeightPx * 0.5f, 0f);
                var offset = new Vector3(offsetXPx, offsetYPx, 0f);
                var scaleVec = new Vector3(clampedScale, clampedScale, 1f);

                _ = Call<PutVector3Fn>(pVis, 13)(pVis, center);         // put_CenterPoint
                _ = Call<PutVector3Fn>(pVis, 21)(pVis, offset);         // put_Offset
                _ = Call<PutFloatFn>(pVis, 23)(pVis, clampedOpacity);   // put_Opacity
                _ = Call<PutVector3Fn>(pVis, 34)(pVis, scaleVec);       // put_Scale
            }
            finally
            {
                SafeRelease(ref pVis);
            }
        }
    }

    public void Hide()
    {
        if (_hwnd != IntPtr.Zero)
            _ = SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpHideWindow);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Hide();
        ReleaseResources();
    }

    private void ReleaseResources()
    {
        SafeRelease(ref _geometricClip);
        SafeRelease(ref _roundedGeometry);
        SafeRelease(ref _tintBrush);
        SafeRelease(ref _tintVisual);
        SafeRelease(ref _backdropVisual);
        SafeRelease(ref _rootVisual);
        SafeRelease(ref _target);
        SafeRelease(ref _compositor);
        SafeRelease(ref _dispatcherQueueController);

        if (_hwnd != IntPtr.Zero)
        {
            _ = DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private static void SetSpriteBrush(IntPtr spriteVisual, IntPtr brush)
    {
        if (TryQi(spriteVisual, ref IidSpriteVisual, out IntPtr pSprite))
        {
            try { _ = Call<PutPtrFn>(pSprite, 7)(pSprite, brush); }
            finally { SafeRelease(ref pSprite); }
        }
    }

    private static void SetVisualClip(IntPtr visual, IntPtr clip)
    {
        if (TryQi(visual, ref IidVisual, out IntPtr pVis))
        {
            try { _ = Call<PutPtrFn>(pVis, 15)(pVis, clip); }
            finally { SafeRelease(ref pVis); }
        }
    }

    private static void SetVisualSize(IntPtr visual, Vector2 size)
    {
        if (TryQi(visual, ref IidVisual, out IntPtr pVis))
        {
            try { _ = Call<PutVector2Fn>(pVis, 36)(pVis, size); }
            finally { SafeRelease(ref pVis); }
        }
    }

    private static bool TryQi(IntPtr unk, ref Guid iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        return unk != IntPtr.Zero && Marshal.QueryInterface(unk, in iid, out result) == 0 && result != IntPtr.Zero;
    }

    private static void SafeRelease(ref IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            Marshal.Release(ptr);
            ptr = IntPtr.Zero;
        }
    }

    private static TDelegate Call<TDelegate>(IntPtr comPtr, int vtableSlot) where TDelegate : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, vtableSlot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
    }

    private static bool EnsureWindowClass()
    {
        if (_windowClassRegistered) return true;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = DefWndProcDelegate,
            hInstance = GetModuleHandle(null),
            lpszClassName = BackdropClassName
        };
        ushort atom = RegisterClassEx(ref wc);
        _windowClassRegistered = atom != 0 || Marshal.GetLastWin32Error() == 1410; // ERROR_CLASS_ALREADY_EXISTS
        return _windowClassRegistered;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRtColor
    {
        public byte A, R, G, B;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateDesktopWindowTargetFn(IntPtr self, IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool isTopmost, out IntPtr target);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateOutPtrFn(IntPtr self, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFromPtrFn(IntPtr self, IntPtr input, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateColorBrushFn(IntPtr self, WinRtColor color, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutPtrFn(IntPtr self, IntPtr value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutVector2Fn(IntPtr self, Vector2 value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutVector3Fn(IntPtr self, Vector3 value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutFloatFn(IntPtr self, float value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutColorFn(IntPtr self, WinRtColor value);

    private static IntPtr TryCreateBlurredHostBackdropBrush(IntPtr pComp, IntPtr hostBackdropBrush)
    {
        IntPtr sourceParam = IntPtr.Zero;
        IntPtr pvSigma = IntPtr.Zero;
        IntPtr pvOpt = IntPtr.Zero;
        IntPtr pvBorder = IntPtr.Zero;
        IntPtr effectUnk = IntPtr.Zero;
        IntPtr effectFactory = IntPtr.Zero;
        IntPtr effectBrush = IntPtr.Zero;
        try
        {
            // 1. Create CompositionEffectSourceParameter("source")
            if (!TryGetActivationFactory("Windows.UI.Composition.CompositionEffectSourceParameter", ref IidEffectSourceParameterFactory, out IntPtr pSrcFactory))
                return IntPtr.Zero;
            try
            {
                if (WindowsCreateString("source", 6, out IntPtr hSrcName) != 0)
                    return IntPtr.Zero;
                try
                {
                    if (Call<CreateFromHStringFn>(pSrcFactory, 6)(pSrcFactory, hSrcName, out sourceParam) != 0 || sourceParam == IntPtr.Zero)
                        return IntPtr.Zero;
                }
                finally { _ = WindowsDeleteString(hSrcName); }
            }
            finally { SafeRelease(ref pSrcFactory); }

            // 2. Create IPropertyValue instances for GaussianBlur properties:
            //    [0] StandardDeviation = 18.0f, [1] Optimization = 1u (Balanced), [2] BorderMode = 1u (Hard)
            if (!TryGetActivationFactory("Windows.Foundation.PropertyValue", ref IidPropertyValueStatics, out IntPtr pPvFactory))
                return IntPtr.Zero;
            try
            {
                if (Call<CreateSinglePvFn>(pPvFactory, 14)(pPvFactory, 18.0f, out pvSigma) != 0)
                    return IntPtr.Zero;
                if (Call<CreateUInt32PvFn>(pPvFactory, 11)(pPvFactory, 1u, out pvOpt) != 0)
                    return IntPtr.Zero;
                if (Call<CreateUInt32PvFn>(pPvFactory, 11)(pPvFactory, 1u, out pvBorder) != 0)
                    return IntPtr.Zero;
            }
            finally { SafeRelease(ref pPvFactory); }

            // 3. Create native COM/WinRT GaussianBlur IGraphicsEffect + IGraphicsEffectD2D1Interop via ComWrappers
            var blurEffect = new GaussianBlurEffectState(sourceParam, pvSigma, pvOpt, pvBorder);
            effectUnk = GaussianBlurComWrappers.Instance.GetOrCreateComInterfaceForObject(blurEffect, CreateComInterfaceFlags.None);
            if (!TryQi(effectUnk, ref IidGraphicsEffect, out IntPtr pGraphicsEffect))
                return IntPtr.Zero;

            // 4. ICompositor::CreateEffectFactory(IGraphicsEffect) -> slot 11
            int hrFactory;
            try
            {
                hrFactory = Call<CreateFromPtrFn>(pComp, 11)(pComp, pGraphicsEffect, out effectFactory);
                if (hrFactory != 0 || effectFactory == IntPtr.Zero)
                {
                    AppLogger.Error($"DComp: CreateEffectFactory hr=0x{hrFactory:X8}");
                    return IntPtr.Zero;
                }
            }
            finally
            {
                SafeRelease(ref pGraphicsEffect);
            }

            // 5. ICompositionEffectFactory::CreateBrush() -> slot 6
            if (!TryQi(effectFactory, ref IidEffectFactory, out IntPtr pFactoryItf))
                return IntPtr.Zero;
            try
            {
                int hrBrush = Call<CreateOutPtrFn>(pFactoryItf, 6)(pFactoryItf, out effectBrush);
                if (hrBrush != 0 || effectBrush == IntPtr.Zero)
                {
                    AppLogger.Error($"DComp: CreateBrush hr=0x{hrBrush:X8}");
                    return IntPtr.Zero;
                }
            }
            finally { SafeRelease(ref pFactoryItf); }

            // 6. ICompositionEffectBrush::SetSourceParameter("source", hostBackdropBrush) -> slot 7
            if (!TryQi(effectBrush, ref IidEffectBrush, out IntPtr pBrushItf))
            {
                SafeRelease(ref effectBrush);
                return IntPtr.Zero;
            }
            try
            {
                if (WindowsCreateString("source", 6, out IntPtr hName) != 0)
                {
                    SafeRelease(ref effectBrush);
                    return IntPtr.Zero;
                }
                try
                {
                    int hrSrc = Call<SetSourceParamFn>(pBrushItf, 7)(pBrushItf, hName, hostBackdropBrush);
                    if (hrSrc != 0)
                    {
                        AppLogger.Error($"DComp: SetSourceParameter hr=0x{hrSrc:X8}");
                        SafeRelease(ref effectBrush);
                        return IntPtr.Zero;
                    }
                }
                finally { _ = WindowsDeleteString(hName); }
            }
            finally { SafeRelease(ref pBrushItf); }

            // Cleanly created GaussianBlur HostBackdropBrush.

            IntPtr result = effectBrush;
            effectBrush = IntPtr.Zero;
            return result;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"TryCreateBlurredHostBackdropBrush failed: {ex.Message}");
            return IntPtr.Zero;
        }
        finally
        {
            SafeRelease(ref effectBrush);
            SafeRelease(ref effectFactory);
            SafeRelease(ref effectUnk);
            SafeRelease(ref pvBorder);
            SafeRelease(ref pvOpt);
            SafeRelease(ref pvSigma);
            SafeRelease(ref sourceParam);
        }
    }

    private static bool TryGetActivationFactory(string className, ref Guid iid, out IntPtr factory)
    {
        factory = IntPtr.Zero;
        if (WindowsCreateString(className, className.Length, out IntPtr hstr) != 0)
            return false;
        try
        {
            return RoGetActivationFactory(hstr, in iid, out factory) == 0 && factory != IntPtr.Zero;
        }
        finally
        {
            _ = WindowsDeleteString(hstr);
        }
    }

    private sealed class GaussianBlurEffectState
    {
        public readonly IntPtr Source;
        public readonly IntPtr[] Props;

        public GaussianBlurEffectState(IntPtr source, IntPtr pvSigma, IntPtr pvOpt, IntPtr pvBorder)
        {
            Source = source;
            Props = [pvSigma, pvOpt, pvBorder];
        }
    }

    /// <summary>
    /// Exposes <see cref="GaussianBlurEffectState"/> to Windows.UI.Composition as a real native WinRT/COM
    /// object implementing IGraphicsEffect, IGraphicsEffectSource, and IGraphicsEffectD2D1Interop without
    /// relying on deprecated built-in IInspectable marshalling.
    /// </summary>
    private sealed class GaussianBlurComWrappers : ComWrappers
    {
        public static readonly GaussianBlurComWrappers Instance = new();

        private static readonly Guid IidGraphicsEffect = new("CB51C0CE-8FE6-4636-B202-861FAA07D8F3");
        private static readonly Guid IidGraphicsEffectSource = new("2D8F9DDC-4339-4EB9-9216-F9DEB75658A2");
        private static readonly Guid IidGraphicsEffectD2D1Interop = new("2FC57384-A068-44D7-A331-30982FCF7177");

        // Keep delegates rooted so GC never collects native thunks.
        private static readonly GetIidsFn DGetIids = GetIidsImpl;
        private static readonly GetRuntimeClassNameFn DGetRuntimeClassName = GetRuntimeClassNameImpl;
        private static readonly GetTrustLevelFn DGetTrustLevel = GetTrustLevelImpl;
        private static readonly GetNameFn DGetName = GetNameImpl;
        private static readonly PutNameFn DPutName = PutNameImpl;

        private static readonly GetEffectIdFn DGetEffectId = GetEffectIdImpl;
        private static readonly GetNamedPropertyMappingFn DGetNamedPropertyMapping = GetNamedPropertyMappingImpl;
        private static readonly GetCountFn DGetPropertyCount = GetPropertyCountImpl;
        private static readonly GetIndexedPtrFn DGetProperty = GetPropertyImpl;
        private static readonly GetIndexedPtrFn DGetSource = GetSourceImpl;
        private static readonly GetCountFn DGetSourceCount = GetSourceCountImpl;

        private static readonly IntPtr EntriesPtr;
        private const int EntryCount = 3;

        static GaussianBlurComWrappers()
        {
            GetIUnknownImpl(out IntPtr fpQi, out IntPtr fpAddRef, out IntPtr fpRelease);

            // IGraphicsEffect vtable (8 slots): IUnknown(3) + IInspectable(3) + get_Name + put_Name
            IntPtr effectVtbl = AllocVtable(
                fpQi, fpAddRef, fpRelease,
                Marshal.GetFunctionPointerForDelegate(DGetIids),
                Marshal.GetFunctionPointerForDelegate(DGetRuntimeClassName),
                Marshal.GetFunctionPointerForDelegate(DGetTrustLevel),
                Marshal.GetFunctionPointerForDelegate(DGetName),
                Marshal.GetFunctionPointerForDelegate(DPutName));

            // IGraphicsEffectD2D1Interop vtable (9 slots): IUnknown(3) + 6 interop methods
            IntPtr interopVtbl = AllocVtable(
                fpQi, fpAddRef, fpRelease,
                Marshal.GetFunctionPointerForDelegate(DGetEffectId),
                Marshal.GetFunctionPointerForDelegate(DGetNamedPropertyMapping),
                Marshal.GetFunctionPointerForDelegate(DGetPropertyCount),
                Marshal.GetFunctionPointerForDelegate(DGetProperty),
                Marshal.GetFunctionPointerForDelegate(DGetSource),
                Marshal.GetFunctionPointerForDelegate(DGetSourceCount));

            int entrySize = Marshal.SizeOf<ComInterfaceEntry>();
            EntriesPtr = Marshal.AllocCoTaskMem(entrySize * EntryCount);
            WriteEntry(EntriesPtr, 0, IidGraphicsEffect, effectVtbl);
            WriteEntry(EntriesPtr, 1, IidGraphicsEffectSource, effectVtbl);
            WriteEntry(EntriesPtr, 2, IidGraphicsEffectD2D1Interop, interopVtbl);
        }

        private static IntPtr AllocVtable(params IntPtr[] slots)
        {
            IntPtr vtbl = Marshal.AllocCoTaskMem(IntPtr.Size * slots.Length);
            for (int i = 0; i < slots.Length; i++)
                Marshal.WriteIntPtr(vtbl, i * IntPtr.Size, slots[i]);
            return vtbl;
        }

        private static void WriteEntry(IntPtr basePtr, int index, Guid iid, IntPtr vtbl)
        {
            var entry = new ComInterfaceEntry { IID = iid, Vtable = vtbl };
            Marshal.StructureToPtr(entry, basePtr + index * Marshal.SizeOf<ComInterfaceEntry>(), false);
        }

        protected override unsafe ComInterfaceEntry* ComputeVtables(object obj, CreateComInterfaceFlags flags, out int count)
        {
            if (obj is GaussianBlurEffectState)
            {
                count = EntryCount;
                return (ComInterfaceEntry*)EntriesPtr;
            }
            count = 0;
            return null;
        }

        protected override object CreateObject(IntPtr externalComObject, CreateObjectFlags flags) =>
            throw new NotSupportedException();

        protected override void ReleaseObjects(System.Collections.IEnumerable objects) { }

        private static int GetIidsImpl(IntPtr self, out uint iidCount, out IntPtr iids)
        {
            iidCount = 0;
            iids = IntPtr.Zero;
            return 0;
        }

        private static int GetRuntimeClassNameImpl(IntPtr self, out IntPtr className)
        {
            className = IntPtr.Zero;
            return 0;
        }

        private static int GetTrustLevelImpl(IntPtr self, out int trustLevel)
        {
            trustLevel = 0;
            return 0;
        }

        private static int GetNameImpl(IntPtr self, out IntPtr name)
        {
            name = IntPtr.Zero;
            return 0;
        }

        private static int PutNameImpl(IntPtr self, IntPtr name) => 0;

        private static int GetEffectIdImpl(IntPtr self, out Guid id)
        {
            id = ClsidD2D1GaussianBlur;
            return 0;
        }

        private static int GetNamedPropertyMappingImpl(IntPtr self, IntPtr name, out uint index, out int mapping)
        {
            index = 0;
            mapping = 0;
            return unchecked((int)0x80070057);
        }

        private static unsafe int GetPropertyCountImpl(IntPtr self, out uint count)
        {
            var state = ComInterfaceDispatch.GetInstance<GaussianBlurEffectState>((ComInterfaceDispatch*)self);
            count = (uint)state.Props.Length;
            return 0;
        }

        private static unsafe int GetPropertyImpl(IntPtr self, uint index, out IntPtr value)
        {
            var state = ComInterfaceDispatch.GetInstance<GaussianBlurEffectState>((ComInterfaceDispatch*)self);
            if (index >= (uint)state.Props.Length)
            {
                value = IntPtr.Zero;
                return unchecked((int)0x80070057);
            }
            value = state.Props[index];
            Marshal.AddRef(value);
            return 0;
        }

        private static unsafe int GetSourceImpl(IntPtr self, uint index, out IntPtr source)
        {
            var state = ComInterfaceDispatch.GetInstance<GaussianBlurEffectState>((ComInterfaceDispatch*)self);
            if (index != 0)
            {
                source = IntPtr.Zero;
                return unchecked((int)0x80070057);
            }
            source = state.Source;
            Marshal.AddRef(source);
            return 0;
        }

        private static int GetSourceCountImpl(IntPtr self, out uint count)
        {
            count = 1;
            return 0;
        }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetIidsFn(IntPtr self, out uint iidCount, out IntPtr iids);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetRuntimeClassNameFn(IntPtr self, out IntPtr className);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetTrustLevelFn(IntPtr self, out int trustLevel);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetNameFn(IntPtr self, out IntPtr name);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int PutNameFn(IntPtr self, IntPtr name);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetEffectIdFn(IntPtr self, out Guid id);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetNamedPropertyMappingFn(IntPtr self, IntPtr name, out uint index, out int mapping);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetCountFn(IntPtr self, out uint count);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetIndexedPtrFn(IntPtr self, uint index, out IntPtr result);
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateFromHStringFn(IntPtr self, IntPtr hstr, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateSinglePvFn(IntPtr self, float value, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateUInt32PvFn(IntPtr self, uint value, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetSourceParamFn(IntPtr self, IntPtr hstrName, IntPtr brush);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, in Guid iid, out IntPtr factory);

    private const int WcaAccentPolicy = 19;
    private const int AccentEnableHostBackdrop = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    private static void EnableHostBackdropPolicy(IntPtr hwnd)
    {
        var accent = new AccentPolicy { AccentState = AccentEnableHostBackdrop };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, buffer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = buffer,
                SizeOfData = size
            };
            _ = SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("CoreMessaging.dll")]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string source, int length, out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoActivateInstance(IntPtr activatableClassId, out IntPtr instance);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
}
