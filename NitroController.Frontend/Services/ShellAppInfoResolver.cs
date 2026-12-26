using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace NitroController.Frontend.Services;

internal sealed record ResolvedAppInfo(string DisplayName, BitmapSource? Icon);

/// <summary>
/// Resolves a Windows SMTC SourceAppUserModelId (AUMID or executable name) to its real
/// Windows Shell display name and app icon via shell:AppsFolder + IShellItemImageFactory,
/// matching the exact source header shown by Windows 11 Quick Settings.
/// </summary>
internal static class ShellAppInfoResolver
{
    private static Guid IidShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private static Guid IidShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    private const uint SigdnNormalDisplay = 0x00000000;
    private const uint SiigbfBiggerSizeOk = 0x00000001;
    private const uint SiigbfIconOnly = 0x00000004;

    private static readonly ConcurrentDictionary<string, ResolvedAppInfo> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ResolvedAppInfo Resolve(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return new ResolvedAppInfo("Media", null);

        return Cache.GetOrAdd(appId, ResolveUncached);
    }

    private static ResolvedAppInfo ResolveUncached(string appId)
    {
        string? shellName = null;
        BitmapSource? icon = null;

        // 1. Primary path: resolve registered AUMID directly via shell:AppsFolder\<AUMID>
        //    Works for PWAs (e.g. com.google.gemini.windows -> "Gemini"), Store apps, and registered Win32 apps.
        if (TryQueryShellItem($@"shell:AppsFolder\{appId}", out string? name1, out BitmapSource? icon1))
        {
            shellName = name1;
            icon = icon1;
        }

        // 2. Fallback for bare Win32 exe names (e.g. "Spotify.exe", "chrome.exe", "firefox.exe"):
        //    locate the running process executable and pull its real Shell icon + ProductName.
        if (icon is null || string.IsNullOrWhiteSpace(shellName))
        {
            string? exePath = TryFindRunningProcessPath(appId);
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                if (TryQueryShellItem(exePath, out _, out BitmapSource? exeIcon) && icon is null)
                    icon = exeIcon;

                if (string.IsNullOrWhiteSpace(shellName))
                {
                    try
                    {
                        var info = FileVersionInfo.GetVersionInfo(exePath);
                        if (!string.IsNullOrWhiteSpace(info.ProductName))
                            shellName = info.ProductName.Trim();
                        else if (!string.IsNullOrWhiteSpace(info.FileDescription))
                            shellName = info.FileDescription.Trim();
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }
            }
        }

        string displayName = !string.IsNullOrWhiteSpace(shellName)
            ? NormalizeDisplayName(shellName)
            : MediaSessionService.FormatFriendlyAppName(appId);

        return new ResolvedAppInfo(displayName, icon);
    }

    private static string NormalizeDisplayName(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];
        return trimmed;
    }

    private static string? TryFindRunningProcessPath(string appId)
    {
        string baseName = appId;
        int bang = baseName.IndexOf('!');
        if (bang > 0) baseName = baseName[..bang];
        if (baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            baseName = baseName[..^4];
        if (string.IsNullOrWhiteSpace(baseName))
            return null;

        try
        {
            foreach (var proc in Process.GetProcessesByName(baseName))
            {
                try
                {
                    string? path = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path))
                        return path;
                }
                catch (Exception ignored) { AppLogger.Ignored(ignored); }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }

        return null;
    }

    private static bool TryQueryShellItem(string parsingName, out string? displayName, out BitmapSource? icon)
    {
        displayName = null;
        icon = null;

        int hr = SHCreateItemFromParsingName(parsingName, IntPtr.Zero, in IidShellItem, out IntPtr shellItem);
        if (hr != 0 || shellItem == IntPtr.Zero)
            return false;

        try
        {
            // IShellItem::GetDisplayName -> vtable slot 5 (IUnknown 0..2, BindToHandler 3, GetParent 4, GetDisplayName 5)
            if (Call<GetDisplayNameFn>(shellItem, 5)(shellItem, SigdnNormalDisplay, out IntPtr pszName) == 0 && pszName != IntPtr.Zero)
            {
                try { displayName = Marshal.PtrToStringUni(pszName); }
                finally { Marshal.FreeCoTaskMem(pszName); }
            }

            // IShellItemImageFactory::GetImage -> vtable slot 3 (IUnknown 0..2, GetImage 3)
            if (Marshal.QueryInterface(shellItem, in IidShellItemImageFactory, out IntPtr imgFactory) == 0 && imgFactory != IntPtr.Zero)
            {
                try
                {
                    var size = new NativeSize { cx = 32, cy = 32 };
                    if (Call<GetImageFn>(imgFactory, 3)(imgFactory, size, SiigbfIconOnly | SiigbfBiggerSizeOk, out IntPtr hBitmap) == 0 && hBitmap != IntPtr.Zero)
                    {
                        try
                        {
                            var bmp = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap,
                                IntPtr.Zero,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmp.Freeze();
                            icon = bmp;
                        }
                        finally
                        {
                            _ = DeleteObject(hBitmap);
                        }
                    }
                }
                finally
                {
                    Marshal.Release(imgFactory);
                }
            }

            return !string.IsNullOrWhiteSpace(displayName) || icon is not null;
        }
        catch
        {
            return false;
        }
        finally
        {
            Marshal.Release(shellItem);
        }
    }

    private static TDelegate Call<TDelegate>(IntPtr comPtr, int vtableSlot) where TDelegate : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, vtableSlot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(fnPtr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int cx;
        public int cy;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDisplayNameFn(IntPtr self, uint sigdnName, out IntPtr ppszName);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetImageFn(IntPtr self, NativeSize size, uint flags, out IntPtr phbm);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(
        string pszPath,
        IntPtr pbc,
        in Guid riid,
        out IntPtr ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);
}
