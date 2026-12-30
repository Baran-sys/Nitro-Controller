using System;
using System.Windows;
using NitroController.Core.Configuration;
using NitroController.Core.Diagnostics;
using NitroController.Frontend.ViewModels;

namespace NitroController.Frontend;

public partial class MainWindow
{
    private DeviceVerificationResult? _welcomeWaiting;

    /// <summary>Waits for the main window when the app started in the tray.</summary>
    private void ShowWelcome(DeviceVerificationResult laptop)
    {
        _welcomeWaiting = laptop;
        IsVisibleChanged += ShowWaitingWelcome;
        ShowWaitingWelcome(this, default);
    }

    private void ShowWaitingWelcome(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) return;
        IsVisibleChanged -= ShowWaitingWelcome;
        // Not inside the visibility change: a dialog cannot be opened there.
        Dispatcher.InvokeAsync(() =>
        {
            if (_welcomeWaiting is not { } laptop || DataContext is not MainViewModel vm) return;
            _welcomeWaiting = null;
            bool previous = App.SuppressAutoHide;
            App.SuppressAutoHide = true;
            try
            {
                ConfigurationService.Instance.Update(cfg => cfg.General.WelcomeShown = true);
                new Views.WelcomeWindow(laptop, Views.WelcomeWindow.FindTuningTools())
                {
                    Owner = IsVisible ? this : null,
                    DataContext = vm
                }.ShowDialog();
            }
            catch (Exception ex) { AppLogger.Error($"[Welcome] {ex.Message}"); }
            finally { App.SuppressAutoHide = previous; }
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}
