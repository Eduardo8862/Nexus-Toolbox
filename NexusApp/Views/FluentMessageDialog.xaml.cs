using System;
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Controls;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace NexusTools.Views
{
    public partial class FluentMessageDialog : FluentWindow
    {
        public MessageBoxResult Result { get; private set; } = MessageBoxResult.None;
        public bool UseBypassExecutionPolicy => BypassPolicyCheckBox.IsChecked == true;

        private MessageBoxResult _primaryResult = MessageBoxResult.OK;
        private MessageBoxResult _secondaryResult = MessageBoxResult.No;
        private MessageBoxResult _cancelResult = MessageBoxResult.Cancel;

        public FluentMessageDialog(
            string message,
            string title,
            MessageBoxButton buttons,
            MessageBoxImage icon,
            string? primaryText = null,
            string? secondaryText = null)
        {
            InitializeComponent();

            Title = title;
            DialogTitleBar.Title = $"{title} — NexusToolbox";
            HeaderTextBlock.Text = title;
            MessageTextBlock.Text = message;

            ConfigureIcon(icon);
            ConfigureButtons(buttons, primaryText, secondaryText);
        }

        private void ConfigureIcon(MessageBoxImage icon)
        {
            // Nota: en MessageBoxImage, Hand/Stop/Error comparten valor (16), Exclamation/Warning (48), Asterisk/Information (64), Question (32)
            if (icon == MessageBoxImage.Error)
            {
                DialogSymbolIcon.Symbol = SymbolRegular.DismissCircle24;
                DialogSymbolIcon.Foreground = new SolidColorBrush(Color.FromRgb(248, 113, 113));
                IconBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(61, 26, 26));
                IconBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            }
            else if (icon == MessageBoxImage.Warning)
            {
                DialogSymbolIcon.Symbol = SymbolRegular.Warning24;
                DialogSymbolIcon.Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36));
                IconBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(69, 26, 3));
                IconBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            }
            else if (icon == MessageBoxImage.Question)
            {
                DialogSymbolIcon.Symbol = SymbolRegular.QuestionCircle24;
                DialogSymbolIcon.Foreground = new SolidColorBrush(Color.FromRgb(56, 189, 248));
                IconBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(15, 47, 68));
                IconBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(2, 132, 199));
            }
            else
            {
                DialogSymbolIcon.Symbol = SymbolRegular.CheckmarkCircle24;
                DialogSymbolIcon.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                IconBadgeBorder.Background = new SolidColorBrush(Color.FromRgb(6, 78, 59));
                IconBadgeBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
            }
        }

        private void ConfigureButtons(MessageBoxButton buttons, string? primaryText, string? secondaryText)
        {
            switch (buttons)
            {
                case MessageBoxButton.OK:
                    _primaryResult = MessageBoxResult.OK;
                    PrimaryBtn.Content = primaryText ?? "Aceptar";
                    SecondaryBtn.Visibility = Visibility.Collapsed;
                    CancelBtn.Visibility = Visibility.Collapsed;
                    break;

                case MessageBoxButton.OKCancel:
                    _primaryResult = MessageBoxResult.OK;
                    _cancelResult = MessageBoxResult.Cancel;
                    PrimaryBtn.Content = primaryText ?? "Aceptar";
                    SecondaryBtn.Visibility = Visibility.Collapsed;
                    CancelBtn.Content = "Cancelar";
                    CancelBtn.Visibility = Visibility.Visible;
                    break;

                case MessageBoxButton.YesNo:
                    _primaryResult = MessageBoxResult.Yes;
                    _secondaryResult = MessageBoxResult.No;
                    PrimaryBtn.Content = primaryText ?? "Sí";
                    SecondaryBtn.Content = secondaryText ?? "No";
                    SecondaryBtn.Visibility = Visibility.Visible;
                    CancelBtn.Visibility = Visibility.Collapsed;
                    break;

                case MessageBoxButton.YesNoCancel:
                    _primaryResult = MessageBoxResult.Yes;
                    _secondaryResult = MessageBoxResult.No;
                    _cancelResult = MessageBoxResult.Cancel;
                    PrimaryBtn.Content = primaryText ?? "Sí";
                    SecondaryBtn.Content = secondaryText ?? "No";
                    SecondaryBtn.Visibility = Visibility.Visible;
                    CancelBtn.Content = "Cancelar";
                    CancelBtn.Visibility = Visibility.Visible;
                    break;
            }
        }

        private void PrimaryBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = _primaryResult;
            DialogResult = true;
            Close();
        }

        private void SecondaryBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = _secondaryResult;
            DialogResult = false;
            Close();
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            Result = _cancelResult;
            DialogResult = false;
            Close();
        }

        public static MessageBoxResult Show(
            Window? owner,
            string message,
            string title = "NexusToolbox",
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage icon = MessageBoxImage.Information)
        {
            var dlg = new FluentMessageDialog(message, title, buttons, icon);
            if (owner != null && owner.IsLoaded && owner.IsVisible)
            {
                dlg.Owner = owner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            dlg.ShowDialog();
            return dlg.Result;
        }

        public static MessageBoxResult Show(
            string message,
            string title = "NexusToolbox",
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage icon = MessageBoxImage.Information)
        {
            Window? activeOwner = Application.Current?.MainWindow;
            return Show(activeOwner, message, title, buttons, icon);
        }

        public static (bool Confirmed, bool BypassExecutionPolicy) ShowSecurityConfirmation(
            Window? owner,
            string toolName,
            string scriptTypeDescription,
            string commandText,
            string elevationNotice,
            bool isPowerShell)
        {
            string msg = $"La herramienta '{toolName}' ejecutará {scriptTypeDescription}.\n¿Deseas autorizar y continuar con su ejecución?";
            var dlg = new FluentMessageDialog(
                msg,
                "Confirmación de Seguridad",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                primaryText: "Autorizar y Ejecutar",
                secondaryText: "Cancelar");

            dlg.DialogSymbolIcon.Symbol = SymbolRegular.ShieldError24;
            dlg.SecurityDetailsPanel.Visibility = Visibility.Visible;
            dlg.SecurityCommandTextBox.Text = commandText;
            dlg.SecurityElevationText.Text = elevationNotice;
            dlg.BypassPolicyCheckBox.Visibility = isPowerShell ? Visibility.Visible : Visibility.Collapsed;
            dlg.BypassPolicyCheckBox.IsChecked = true;

            if (owner != null && owner.IsLoaded && owner.IsVisible)
            {
                dlg.Owner = owner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            dlg.ShowDialog();
            return (dlg.Result == MessageBoxResult.Yes, dlg.UseBypassExecutionPolicy);
        }
    }
}

