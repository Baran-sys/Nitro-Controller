using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class FramelessWindowTitleTests
{
    [TestMethod]
    public void ChangingTitleOfPopupStyledWindow_UpdatesNativeTitleWithoutOverflow()
    {
        List<Exception> errors = [];
        string nativeTitle = string.Empty;
        bool popupStyle = false;
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.UnhandledException += (_, e) => { errors.Add(e.Exception); e.Handled = true; };
            dispatcher.BeginInvoke(() =>
            {
                var window = new Window
                {
                    Title = "Before", WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, Width = 80, Height = 60
                };
                WindowSystemShadow.SetEnable(window, true);
                window.Show();
                dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    IntPtr hwnd = new WindowInteropHelper(window).Handle;
                    popupStyle = (GetWindowLongPtr(hwnd, -16) & WindowSystemShadow.WsPopup) != 0;
                    try { window.Title = "After"; }
                    catch (Exception ex) { errors.Add(ex); }
                    var text = new StringBuilder(64);
                    _ = GetWindowText(hwnd, text, text.Capacity);
                    nativeTitle = text.ToString();
                    window.Close();
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                });
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)), "Window test timed out.");

        Assert.IsTrue(popupStyle, "The regression only exists while WS_POPUP is set.");
        Assert.IsEmpty(errors, string.Join(Environment.NewLine, errors));
        Assert.AreEqual("After", nativeTitle);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
}
