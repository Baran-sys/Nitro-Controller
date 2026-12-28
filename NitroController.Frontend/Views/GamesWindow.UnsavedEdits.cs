using System.ComponentModel;
using System.Windows;

namespace NitroController.Frontend.Views;

/// <summary>Asks before edited game settings are lost.</summary>
public partial class GamesWindow : Services.IUnsavedEdits
{
    private bool _askingAboutEdits;
    bool Services.IUnsavedEdits.HasUnsavedEdits => _viewModel?.HasUnsavedGameEdits == true;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (IsVisible && !_askingAboutEdits) CommitPowerLimits();
        if (IsVisible && _viewModel?.HasUnsavedGameEdits == true)
        {
            // Ask after this close attempt has ended. An app that is shutting down ignores Cancel and is not held up.
            e.Cancel = true;
            Dispatcher.BeginInvoke(() =>
            {
                if (IsVisible && !_askingAboutEdits && ConfirmUnsavedEdits()) Close();
            });
        }
        base.OnClosing(e);
    }

    /// <summary>Asks what to do with unsaved edits. Returns false when the user wants to keep editing or saving failed.</summary>
    internal bool ConfirmUnsavedEdits()
    {
        if (_askingAboutEdits || _viewModel is null) return false;
        CommitPowerLimits();
        if (!_viewModel.HasUnsavedGameEdits) return true;
        _askingAboutEdits = true;
        try
        {
            var question = new CustomModalDialog
            {
                Title = "Nitro-Controller \u2022 Games",
                HeaderSubtitle = " \u2022 Games",
                Message = Services.LocalizationService.Translate("Your game settings have changes that are not saved. Save them?"),
                ConfirmText = "Save",
                CancelText = "Don't Save",
                ShowCancelButton = true,
                FocusConfirmButton = true
            };
            if (IsVisible) question.Owner = this;
            else question.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            switch (question.ShowDialog())
            {
                case true: _viewModel.SaveSelectedGameProfile(); break;
                case false: _viewModel.DiscardGameEdits(); break;
            }
            return !_viewModel.HasUnsavedGameEdits;
        }
        finally { _askingAboutEdits = false; }
    }
}
