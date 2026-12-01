using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NexusTools.Services;
using Wpf.Ui.Controls;

using NexusTools.Models;

namespace NexusTools.Views
{
    public partial class OfficeDownloadDialog : FluentWindow
    {
        private bool _isOffline = true;
        public OfficeDownloadOption? SelectedOption { get; private set; }
        public DownloadDialogMode Mode { get; private set; }
        public DialogActionTaken ActionTaken { get; private set; } = DialogActionTaken.Cancelled;

        public OfficeDownloadDialog(DownloadDialogMode mode = DownloadDialogMode.Configure)
        {
            InitializeComponent();
            Mode = mode;

            if (Mode == DownloadDialogMode.InstallLocal)
            {
                ConfirmSelectionButton.Visibility = Visibility.Collapsed;
                DownloadToUsbButton.Visibility = Visibility.Collapsed;
                InstallLocalButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
                _isOffline = false;
            }
            else if (Mode == DownloadDialogMode.DownloadToUsb)
            {
                ConfirmSelectionButton.Visibility = Visibility.Collapsed;
                InstallLocalButton.Visibility = Visibility.Collapsed;
                DownloadToUsbButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
                _isOffline = true;
            }
            else
            {
                ConfirmSelectionButton.Visibility = Visibility.Visible;
                InstallLocalButton.Visibility = Visibility.Visible;
                DownloadToUsbButton.Visibility = Visibility.Visible;
                _isOffline = false;
            }

            Loaded += OfficeDownloadDialog_Loaded;
        }

        private void OfficeDownloadDialog_Loaded(object sender, RoutedEventArgs e)
        {
            // Cargar Familias
            FamilyComboBox.ItemsSource = OfficeDownloadService.Families;
            FamilyComboBox.SelectedItem = "Microsoft 365 / Sub";

            // Cargar Idiomas
            LanguageComboBox.ItemsSource = OfficeDownloadService.Languages;

            // Intentar preseleccionar según cultura del sistema
            string sysCulture = System.Globalization.CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
            var matchedLang = OfficeDownloadService.Languages.FirstOrDefault(l => l.Code.Equals(sysCulture, StringComparison.OrdinalIgnoreCase))
                ?? OfficeDownloadService.Languages.FirstOrDefault(l => l.Code.StartsWith("es"))
                ?? OfficeDownloadService.Languages[0];

            LanguageComboBox.SelectedItem = matchedLang;

            UpdateModeCardsVisual();
            UpdateProductsList();
        }

        private void UpdateModeCardsVisual()
        {
            var accentBrush = (Brush)FindResource("AccentFillColorDefaultBrush");
            var strokeBrush = (Brush)FindResource("CardStrokeColorDefaultBrush");

            if (_isOffline)
            {
                CardOffline.BorderBrush = accentBrush;
                CardOffline.BorderThickness = new Thickness(2);

                CardOnline.BorderBrush = strokeBrush;
                CardOnline.BorderThickness = new Thickness(1);
            }
            else
            {
                CardOnline.BorderBrush = accentBrush;
                CardOnline.BorderThickness = new Thickness(2);

                CardOffline.BorderBrush = strokeBrush;
                CardOffline.BorderThickness = new Thickness(1);
            }

            UpdatePreview();
        }

        private void CardOffline_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _isOffline = true;
            UpdateModeCardsVisual();
        }

        private void CardOnline_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _isOffline = false;
            UpdateModeCardsVisual();
        }

        private void FamilyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateProductsList();
        }

        private void UpdateProductsList()
        {
            if (FamilyComboBox.SelectedItem is string family)
            {
                var products = OfficeDownloadService.GetProductsForFamily(family);
                ProductComboBox.ItemsSource = products;
                if (products.Count > 0)
                {
                    ProductComboBox.SelectedIndex = 0;
                }
            }
            UpdatePreview();
        }

        private void ProductComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
        }

        private void ArchComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (!IsLoaded) return;

            var product = ProductComboBox.SelectedItem as OfficeProduct;
            var language = LanguageComboBox.SelectedItem as OfficeLanguage;
            string arch = (ArchComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "x64";

            if (product == null || language == null) return;

            IncludedAppsTextBlock.Text = product.IncludedApps;
            ChannelTextBlock.Text = product.Channel;

            // Validación de soporte offline
            if (_isOffline && !product.SupportsOffline)
            {
                OfflineWarningTextBlock.Text = $"⚠️ {product.DisplayName} no cuenta con imagen .IMG autónoma oficial en Microsoft CDN. Se recomienda usar la modalidad Online (.EXE).";
                DownloadToUsbButton.IsEnabled = false;
            }
            else
            {
                OfflineWarningTextBlock.Text = "";
                DownloadToUsbButton.IsEnabled = true;
            }

            var option = OfficeDownloadService.BuildDownloadOption(product, language, _isOffline, arch);
            SelectedOption = option;

            FileNameTextBlock.Text = option.FileName;
            BadgeSizeTextBlock.Text = _isOffline ? "~4.5 GB" : "~6.8 MB";

            if (_isOffline)
            {
                SummaryDetailsTextBlock.Text = $"Tamaño: ~4.5 - 5.1 GB • Arquitectura: x32/x64 combinadas • CDN: officecdn.microsoft.com";
            }
            else
            {
                SummaryDetailsTextBlock.Text = $"Tamaño: ~6.8 MB • Arquitectura: {arch} • CDN: c2rsetup.officeapps.live.com";
            }

            ModeHelpTextBlock.Visibility = Visibility.Visible;

            if (Mode == DownloadDialogMode.Configure)
            {
                if (_isOffline)
                {
                    DownloadToUsbButton.Appearance = ControlAppearance.Primary;
                    InstallLocalButton.Appearance = ControlAppearance.Secondary;
                    ModeHelpTextBlock.Text = "ℹ️ Imagen completa (.IMG ~4.5 GB) ideal para llevar en USB e instalar en cualquier PC sin requerir internet.";
                }
                else
                {
                    InstallLocalButton.Appearance = ControlAppearance.Primary;
                    DownloadToUsbButton.Appearance = ControlAppearance.Secondary;
                    ModeHelpTextBlock.Text = "ℹ️ Instalador ligero (.EXE ~6.8 MB) ideal para instalar en esta PC rápidamente descargando directo de Microsoft.";
                }
            }
            else if (Mode == DownloadDialogMode.InstallLocal)
            {
                InstallLocalButton.Appearance = ControlAppearance.Primary;
                ModeHelpTextBlock.Text = _isOffline
                    ? "ℹ️ Se descargará la imagen completa (~4.5 GB), se montará como unidad virtual en este equipo y se ejecutará automáticamente setup.exe."
                    : "ℹ️ Se descargará el instalador ligero Click-to-Run (~6.8 MB) e iniciará la instalación directa de Office en este equipo.";
            }
            else // DownloadToUsb
            {
                DownloadToUsbButton.Appearance = ControlAppearance.Primary;
                ModeHelpTextBlock.Text = _isOffline
                    ? "ℹ️ Se guardará la imagen offline completa (~4.5 GB) en tu memoria USB para llevar e instalar en cualquier equipo."
                    : "ℹ️ Se guardará el instalador Click-to-Run (~6.8 MB) en tu memoria USB.";
            }
        }

        private void ConfirmSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedOption == null) return;
            ActionTaken = DialogActionTaken.SelectedOnly;
            DialogResult = true;
            Close();
        }

        private void InstallLocalButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedOption == null) return;
            ActionTaken = DialogActionTaken.InstallLocal;
            DialogResult = true;
            Close();
        }

        private void DownloadToUsbButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedOption == null) return;
            ActionTaken = DialogActionTaken.DownloadToUsb;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedOption = null;
            ActionTaken = DialogActionTaken.Cancelled;
            DialogResult = false;
            Close();
        }
    }
}
