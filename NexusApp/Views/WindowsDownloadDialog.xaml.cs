using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NexusTools.Services;
using Wpf.Ui.Controls;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

using NexusTools.Models;

namespace NexusTools.Views
{
    public partial class WindowsDownloadDialog : FluentWindow
    {
        public WindowsDownloadOption? SelectedOption { get; private set; }
        public DownloadDialogMode Mode { get; private set; }
        public DialogActionTaken ActionTaken { get; private set; } = DialogActionTaken.Cancelled;
        private CancellationTokenSource? _cts;
        private bool _isSentinelBlocked = false;
        private System.Windows.Threading.DispatcherTimer? _cooldownTimer;
        private int _cooldownSecondsRemaining = 0;

        public WindowsDownloadDialog(DownloadDialogMode mode = DownloadDialogMode.Configure)
        {
            InitializeComponent();
            Mode = mode;

            if (Mode == DownloadDialogMode.InstallLocal)
            {
                DestinationTitleTextBlock.Text = "Instalación / Actualización en esta PC";
                DestinationDescTextBlock.Text = "Se descargará la imagen ISO oficial (~6 GB), se montará automáticamente como unidad virtual en este equipo y se ejecutará setup.exe para iniciar el asistente de instalación o actualización de Windows.";
                DestinationIcon.Symbol = SymbolRegular.Desktop24;
                ConfirmSelectionButton.Visibility = Visibility.Collapsed;
                DownloadToUsbButton.Visibility = Visibility.Collapsed;
                InstallLocalButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
            }
            else if (Mode == DownloadDialogMode.DownloadToUsb)
            {
                DestinationTitleTextBlock.Text = "Descarga de Imagen ISO para Ventoy / USB";
                DestinationDescTextBlock.Text = "Se descargará la imagen ISO oficial directamente de Microsoft y se ubicará en tu memoria USB para bootear con Ventoy.";
                DestinationIcon.Symbol = SymbolRegular.ArrowDownload24;
                ConfirmSelectionButton.Visibility = Visibility.Collapsed;
                InstallLocalButton.Visibility = Visibility.Collapsed;
                DownloadToUsbButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
            }
            else // Configure
            {
                DestinationTitleTextBlock.Text = "Opciones de Descarga e Instalación de Windows";
                DestinationDescTextBlock.Text = "Genera enlaces oficiales directos desde los servidores de Microsoft. Puedes descargarlo a tu memoria USB o montarlo e instalarlo directamente en este equipo.";
                ConfirmSelectionButton.Visibility = Visibility.Visible;
                InstallLocalButton.Visibility = Visibility.Visible;
                DownloadToUsbButton.Visibility = Visibility.Visible;
            }

            Loaded += WindowsDownloadDialog_Loaded;
            Closed += (s, e) =>
            {
                _cts?.Cancel();
                _cooldownTimer?.Stop();
            };
        }

        private void WindowsDownloadDialog_Loaded(object sender, RoutedEventArgs e)
        {
            VersionComboBox.ItemsSource = WindowsDownloadService.AvailableVersions;
            VersionComboBox.SelectedIndex = 0;

            LanguageComboBox.ItemsSource = WindowsDownloadService.AvailableLanguages;

            // Intentar preseleccionar según cultura local
            string sysCulture = System.Globalization.CultureInfo.CurrentUICulture.Name.ToLowerInvariant();
            var matchedLang = WindowsDownloadService.AvailableLanguages.FirstOrDefault(l => l.Code.Equals(sysCulture, StringComparison.OrdinalIgnoreCase))
                ?? WindowsDownloadService.AvailableLanguages.FirstOrDefault(l => l.Code.StartsWith("es"))
                ?? WindowsDownloadService.AvailableLanguages[0];

            LanguageComboBox.SelectedItem = matchedLang;

            UpdateArchitectures();
            UpdatePreview();
        }

        private void VersionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateArchitectures();
            UpdatePreview();
            UpdateActionButtonsState();
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
            UpdateActionButtonsState();
        }

        private void ArchComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
            UpdateActionButtonsState();
        }

        private void UpdateArchitectures()
        {
            if (VersionComboBox.SelectedItem is not WindowsVersionItem version) return;

            ArchComboBox.Items.Clear();
            foreach (var arch in version.SupportedArchitectures)
            {
                var item = new ComboBoxItem
                {
                    Content = arch == "x64" ? "64 bits (x64) [Recomendada]" : (arch == "x86" ? "32 bits (x86)" : "ARM64 (Qualcomm/Snapdragon)"),
                    Tag = arch
                };
                ArchComboBox.Items.Add(item);
            }

            if (ArchComboBox.Items.Count > 0)
            {
                ArchComboBox.SelectedIndex = 0;
            }
        }

        private void UpdatePreview()
        {
            if (!IsLoaded) return;

            var version = VersionComboBox.SelectedItem as WindowsVersionItem;
            var language = LanguageComboBox.SelectedItem as WindowsLanguageItem;
            string arch = (ArchComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "x64";

            if (version == null || language == null) return;

            string fileName = WindowsDownloadService.DeriveFileName(version, language, arch);
            FileNameTextBlock.Text = fileName;

            if (version.Key.Contains("11"))
            {
                BadgeSizeTextBlock.Text = "~6.2 GB";
                SummaryDetailsTextBlock.Text = $"Windows 11 {arch} • {language.DisplayName} • Microsoft CDN Oficial";
            }
            else
            {
                BadgeSizeTextBlock.Text = "~5.8 GB";
                SummaryDetailsTextBlock.Text = $"Windows 10 {arch} • {language.DisplayName} • Microsoft CDN Oficial";
            }
        }

        private bool HasValidManualUrl()
        {
            string url = ManualUrlTextBox?.Text?.Trim() ?? string.Empty;
            return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                   url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private void UpdateActionButtonsState()
        {
            if (_isSentinelBlocked && !HasValidManualUrl())
            {
                ConfirmSelectionButton.IsEnabled = false;
                InstallLocalButton.IsEnabled = false;
                DownloadToUsbButton.IsEnabled = false;
                CancelButton.IsEnabled = true;
            }
            else if (_cooldownSecondsRemaining > 0 && !HasValidManualUrl())
            {
                ConfirmSelectionButton.IsEnabled = false;
                InstallLocalButton.IsEnabled = false;
                DownloadToUsbButton.IsEnabled = false;
                CancelButton.IsEnabled = true;
            }
            else
            {
                ConfirmSelectionButton.IsEnabled = true;
                InstallLocalButton.IsEnabled = true;
                DownloadToUsbButton.IsEnabled = true;
                CancelButton.IsEnabled = true;
            }
        }

        private void StartCooldown(int seconds = 15)
        {
            _cooldownSecondsRemaining = seconds;
            UpdateActionButtonsState();

            if (_cooldownTimer == null)
            {
                _cooldownTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(1)
                };
                _cooldownTimer.Tick += CooldownTimer_Tick;
            }

            _cooldownTimer.Stop();
            _cooldownTimer.Start();
            UpdateCooldownMessage();
        }

        private void CooldownTimer_Tick(object? sender, EventArgs e)
        {
            _cooldownSecondsRemaining--;
            if (_cooldownSecondsRemaining <= 0)
            {
                _cooldownTimer?.Stop();
                if (!_isSentinelBlocked)
                {
                    UpdateActionButtonsState();
                    StatusInfoTextBlock.Text = "Listo para reintentar o ingresar enlace manual.";
                    StatusInfoTextBlock.ToolTip = null;
                    StatusInfoTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush");
                }
            }
            else
            {
                UpdateCooldownMessage();
            }
        }

        private void UpdateCooldownMessage()
        {
            StatusInfoTextBlock.Text = $"Pausa de seguridad: espera {_cooldownSecondsRemaining}s para volver a consultar a Microsoft.";
            StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.Orange;
        }

        private void ManualUrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (HasValidManualUrl())
            {
                StatusInfoTextBlock.Text = "✓ Enlace manual verificado. Listo para continuar.";
                StatusInfoTextBlock.ToolTip = null;
                StatusInfoTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush");
                _cooldownTimer?.Stop();
                UpdateActionButtonsState();
            }
            else if (_isSentinelBlocked)
            {
                StatusInfoTextBlock.Text = "⚠️ Generación automática pausada por Microsoft (715-123130). Pega el enlace arriba.";
                StatusInfoTextBlock.ToolTip = "Microsoft aplicó una restricción temporal por consultas frecuentes. NexusTools detuvo los reintentos automáticos para proteger tu conexión. Usa 'Abrir Portal Web' para obtener el enlace oficial.";
                StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
                UpdateActionButtonsState();
            }
            else
            {
                UpdateActionButtonsState();
            }
        }

        private void OpenPortalButton_Click(object sender, RoutedEventArgs e)
        {
            var version = VersionComboBox.SelectedItem as WindowsVersionItem;
            string portalUrl = version?.OfficialPortalUrl ?? "https://www.microsoft.com/software-download/windows11";

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = portalUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"No se pudo abrir el navegador: {ex.Message}", "Error al abrir portal", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void SetActionButtonsEnabled(bool isEnabled)
        {
            ConfirmSelectionButton.IsEnabled = isEnabled;
            InstallLocalButton.IsEnabled = isEnabled;
            DownloadToUsbButton.IsEnabled = isEnabled;
            CancelButton.IsEnabled = true;
        }

        private async Task<bool> PrepareDownloadOptionAsync()
        {
            var version = VersionComboBox.SelectedItem as WindowsVersionItem;
            var language = LanguageComboBox.SelectedItem as WindowsLanguageItem;
            string arch = (ArchComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "x64";

            if (version == null || language == null) return false;

            // 1. Si el usuario ingresó manualmente un enlace
            string manualUrl = ManualUrlTextBox.Text.Trim();
            if (HasValidManualUrl())
            {
                SelectedOption = new WindowsDownloadOption
                {
                    Version = version,
                    Language = language,
                    Architecture = arch,
                    DownloadUrl = manualUrl,
                    FileName = WindowsDownloadService.DeriveFileName(version, language, arch, manualUrl),
                    EstimatedSize = BadgeSizeTextBlock.Text
                };
                return true;
            }

            // Si está bloqueado por Sentinel y no hay URL manual, no permitir reintentar automáticamente
            if (_isSentinelBlocked)
            {
                SentinelCard.Visibility = Visibility.Visible;
                StatusInfoTextBlock.Text = "⚠️ Generación automática pausada por Microsoft (715-123130). Pega el enlace oficial arriba.";
                StatusInfoTextBlock.ToolTip = "Microsoft aplicó una restricción temporal por consultas frecuentes. NexusTools detuvo los reintentos automáticos para proteger tu conexión. Usa 'Abrir Portal Web' para obtener el enlace oficial.";
                StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
                UpdateActionButtonsState();
                ManualUrlTextBox.Focus();
                return false;
            }

            // 2. Generación automática mediante Microsoft API
            _cts = new CancellationTokenSource();
            GeneratingProgressBar.Visibility = Visibility.Visible;
            SetActionButtonsEnabled(false);
            StatusInfoTextBlock.Text = "Conectando con servidores de Microsoft para generar enlace oficial...";
            StatusInfoTextBlock.ToolTip = null;
            StatusInfoTextBlock.Foreground = (System.Windows.Media.Brush)FindResource("AccentFillColorDefaultBrush");

            try
            {
                var (success, downloadUrl, error) = await WindowsDownloadService.GenerateDownloadUrlAsync(version, language, arch, _cts.Token);

                GeneratingProgressBar.Visibility = Visibility.Collapsed;

                if (success && !string.IsNullOrEmpty(downloadUrl))
                {
                    SetActionButtonsEnabled(true);
                    SelectedOption = new WindowsDownloadOption
                    {
                        Version = version,
                        Language = language,
                        Architecture = arch,
                        DownloadUrl = downloadUrl,
                        FileName = WindowsDownloadService.DeriveFileName(version, language, arch, downloadUrl),
                        EstimatedSize = BadgeSizeTextBlock.Text
                    };
                    return true;
                }

                if (string.Equals(error, "SentinelReject", StringComparison.OrdinalIgnoreCase))
                {
                    _isSentinelBlocked = true;
                    SentinelCard.Visibility = Visibility.Visible;
                    StatusInfoTextBlock.Text = "⚠️ Generación automática bloqueada por Microsoft (715-123130). Copia el enlace oficial con 'Abrir Portal Web'.";
                    StatusInfoTextBlock.ToolTip = "Microsoft Sentinel detectó solicitudes reiteradas desde tu red y bloqueó temporalmente las consultas automatizadas. Para no prolongar la restricción, NexusTools ha pausado los intentos automáticos.";
                    StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
                    UpdateActionButtonsState();
                    ManualUrlTextBox.Focus();
                }
                else
                {
                    StatusInfoTextBlock.Text = $"Error: {error ?? "No se pudo generar el enlace"}";
                    StatusInfoTextBlock.ToolTip = null;
                    StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
                    SentinelCard.Visibility = Visibility.Visible;
                    StartCooldown(15);
                }
                return false;
            }
            catch (Exception ex)
            {
                GeneratingProgressBar.Visibility = Visibility.Collapsed;
                StatusInfoTextBlock.Text = $"Excepción: {ex.Message}";
                StatusInfoTextBlock.ToolTip = null;
                StatusInfoTextBlock.Foreground = System.Windows.Media.Brushes.OrangeRed;
                StartCooldown(15);
                return false;
            }
        }

        private async void ConfirmSelectionButton_Click(object sender, RoutedEventArgs e)
        {
            if (await PrepareDownloadOptionAsync())
            {
                ActionTaken = DialogActionTaken.SelectedOnly;
                DialogResult = true;
                Close();
            }
        }

        private async void InstallLocalButton_Click(object sender, RoutedEventArgs e)
        {
            if (await PrepareDownloadOptionAsync())
            {
                ActionTaken = DialogActionTaken.InstallLocal;
                DialogResult = true;
                Close();
            }
        }

        private async void DownloadToUsbButton_Click(object sender, RoutedEventArgs e)
        {
            if (await PrepareDownloadOptionAsync())
            {
                ActionTaken = DialogActionTaken.DownloadToUsb;
                DialogResult = true;
                Close();
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
            SelectedOption = null;
            ActionTaken = DialogActionTaken.Cancelled;
            DialogResult = false;
            Close();
        }
    }
}
