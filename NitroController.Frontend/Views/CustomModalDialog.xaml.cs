using System.Windows;

namespace NitroController.Frontend.Views
{
    public partial class CustomModalDialog : Window
    {
        private bool? _result;
        public bool AllowClose { get; set; } = true;
        public Action? OnCancelRequested { get; set; }
        /// <summary>Set when the confirm button is the safe choice, as in a question about saving.</summary>
        public bool FocusConfirmButton { get; set; }

        public bool ShowProgress
        {
            get => ProgressPanel.Visibility == Visibility.Visible;
            set => ProgressPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }

        public bool ShowConfirmButton
        {
            get => ConfirmButton.Visibility == Visibility.Visible;
            set
            {
                ConfirmButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                UpdateButtonsColumns();
            }
        }

        public void UpdateProgress(double percent, string? detail = null, bool indeterminate = false)
        {
            if (!Dispatcher.CheckAccess())
            {
                _ = Dispatcher.BeginInvoke(() => UpdateProgress(percent, detail, indeterminate));
                return;
            }

            ProgressPanel.Visibility = Visibility.Visible;
            ModalProgressBar.IsIndeterminate = indeterminate;
            if (!indeterminate)
                ModalProgressBar.Value = Math.Clamp(percent, 0, 100);
            if (detail is not null)
                ProgressDetailText.Text = detail;
        }

        private void UpdateButtonsColumns()
        {
            int count = (CancelButton.Visibility == Visibility.Visible ? 1 : 0)
                      + (ConfirmButton.Visibility == Visibility.Visible ? 1 : 0);
            ButtonsPanel.Columns = Math.Max(1, count);
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!AllowClose) e.Cancel = true;
        }

        public CustomModalDialog()
        {
            InitializeComponent();
            // Standalone unit tests run with Application.Current == null and rely on the local
            // XAML ResourceDictionary; inside the live app, clear it so ThemeManager brushes win.
            if (Application.Current?.Resources != null)
                Resources.MergedDictionaries.Clear();
            // Without a focused button neither Tab nor a screen reader starts inside the dialog. The safe choice
            // gets the focus, because a dialog can open while the user is typing.
            Loaded += (_, _) => (ShowCancelButton && !FocusConfirmButton ? CancelButton : ConfirmButton).Focus();
        }

        /// <summary>
        /// Shows the window modally and returns the choice recorded by its custom buttons.
        /// Keeping the result ourselves avoids assigning Window.DialogResult after WPF has
        /// already begun closing the borderless window.
        /// </summary>
        public new bool? ShowDialog()
        {
            bool previousSuppression = App.SuppressAutoHide;
            App.SuppressAutoHide = true;
            try
            {
                _result = null;
                base.ShowDialog();
                return _result;
            }
            finally { App.SuppressAutoHide = previousSuppression; }
        }

        public string HeaderSubtitle
        {
            get => HeaderBar.Subtitle;
            set => HeaderBar.Subtitle = value;
        }

        public string Message
        {
            get => MessageText.Text;
            set => MessageText.Text = value;
        }

        public string ConfirmText
        {
            get => ConfirmButton.Content?.ToString() ?? string.Empty;
            set => ConfirmButton.Content = value;
        }

        public string CancelText
        {
            get => CancelButton.Content?.ToString() ?? string.Empty;
            set => CancelButton.Content = value;
        }

        public bool ConfirmEnabled
        {
            get => ConfirmButton.IsEnabled;
            set => ConfirmButton.IsEnabled = value;
        }

        public bool ShowCancelButton
        {
            get => CancelButton.Visibility == Visibility.Visible;
            set
            {
                CancelButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                UpdateButtonsColumns();
            }
        }

        private void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            _result = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _result = false;
            if (OnCancelRequested is not null)
            {
                CancelButton.IsEnabled = false;
                OnCancelRequested.Invoke();
                return;
            }
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _result = null;
            Close();
        }
    }
}
