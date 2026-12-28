using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace NitroController.Frontend.Services;

/// <summary>
/// Opens programs with the signed-in user's normal rights although this app runs as administrator.
/// The request is handed to the desktop (Explorer), which starts the program itself. If that is not
/// possible nothing is started: a program is never opened as administrator as a fallback.
/// </summary>
internal static class UnelevatedLauncher
{
    private static readonly Guid SidTopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    private static readonly Guid IidDispatch = new("00020400-0000-0000-C000-000000000046");
    private const int ShellWindowsDesktop = 8;
    private const int FindWindowNeedDispatch = 1;
    private const uint ViewBackground = 0;
    private const int ShowNormal = 1;
    private const int AnyProcess = -1;

    internal static bool IsSupportedProgram(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && Path.IsPathFullyQualified(path)
        && Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk"
        && File.Exists(path);

    public static Task<bool> OpenAsync(string path)
    {
        if (!IsSupportedProgram(path))
        {
            AppLogger.Log("TurboKey: the selected program is missing or not an .exe/.lnk file.");
            return Task.FromResult(false);
        }

        return RunOnDesktopAsync(path, Path.GetDirectoryName(path) ?? "", "TurboKey: program");
    }

    /// <summary>Opens a web page in the user's browser, which would otherwise run as administrator too.</summary>
    public static Task<bool> OpenWebPageAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? page) || page.Scheme != Uri.UriSchemeHttps)
            return Task.FromResult(false);
        return RunOnDesktopAsync(page.AbsoluteUri, "", $"Web page {page.AbsoluteUri}");
    }

    private static Task<bool> RunOnDesktopAsync(string target, string workingDirectory, string description)
    {
        // Explorer's COM objects need an STA thread; a busy Explorer must not block the UI.
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                OpenThroughDesktop(target, workingDirectory);
                result.SetResult(true);
            }
            catch (Exception ex)
            {
                AppLogger.Error($"{description} could not be opened through the desktop: {ex.Message}");
                result.SetResult(false);
            }
        }) { IsBackground = true, Name = "NitroControllerUnelevatedLauncher" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static void OpenThroughDesktop(string target, string workingDirectory)
    {
        var windows = (IShellWindows)new ShellWindows();
        object location = 0; // CSIDL_DESKTOP
        object empty = Type.Missing;
        object desktop = windows.FindWindowSW(ref location, ref empty, ShellWindowsDesktop, out _, FindWindowNeedDispatch)
            ?? throw new InvalidOperationException("The desktop is not available.");

        Guid service = SidTopLevelBrowser;
        Guid browserId = typeof(IShellBrowser).GUID;
        var browser = (IShellBrowser)((IServiceProvider)desktop).QueryService(ref service, ref browserId);
        Guid dispatch = IidDispatch;
        dynamic folderView = browser.QueryActiveShellView().GetItemObject(ViewBackground, ref dispatch);

        AllowSetForegroundWindow(AnyProcess); // Let the program come to the front.
        folderView.Application.ShellExecute(target, "", workingDirectory, "open", ShowNormal);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")]
    private class ShellWindows { }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IShellWindows
    {
        [DispId(0x60020008)]
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object? FindWindowSW(ref object location, ref object root, int windowClass, out int handle, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [return: MarshalAs(UnmanagedType.Interface)]
        object QueryService(ref Guid service, ref Guid interfaceId);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        void Slot3(); void Slot4(); void Slot5(); void Slot6(); void Slot7(); void Slot8();
        void Slot9(); void Slot10(); void Slot11(); void Slot12(); void Slot13(); void Slot14();
        IShellView QueryActiveShellView();
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        void Slot3(); void Slot4(); void Slot5(); void Slot6(); void Slot7(); void Slot8();
        void Slot9(); void Slot10(); void Slot11(); void Slot12(); void Slot13(); void Slot14();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object GetItemObject(uint item, ref Guid interfaceId);
    }
}
