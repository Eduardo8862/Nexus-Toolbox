using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NexusTools.Models;
using NexusTools.Services;
using Wpf.Ui.Controls;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace NexusTools.Views
{
    public partial class AddEditCloudPackageDialog : FluentWindow
    {
        private readonly CloudPackageItem? _packageToEdit;
        private readonly bool _isEditing;
        private string? _workingBase64;
        private bool _isCustomLogoModified;

        public CloudPackageItem ResultPackage { get; private set; }

        public AddEditCloudPackageDialog(CloudPackageItem? packageToEdit = null, IEnumerable<string>? existingCategories = null)
        {
            InitializeComponent();

            _packageToEdit = packageToEdit;
            _isEditing = packageToEdit != null;
            ResultPackage = packageToEdit ?? new CloudPackageItem();

            // Cargar categorías existentes en el ComboBox
            CategoryComboBox.Items.Clear();
            var cats = (existingCategories ?? Enumerable.Empty<string>())
                .Where(c => !string.IsNullOrWhiteSpace(c) && !c.Equals("Todas", StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .OrderBy(c => c)
                .ToList();

            if (cats.Count == 0)
            {
                cats = new List<string> { "Utilidades", "Navegadores", "Multimedia", "Desarrollo", "Diagnostico & Pro", "Comunicaciones", "Ofimatica & PDF", "Servidores & Red", "Juegos & Launchers" };
            }

            foreach (var cat in cats)
            {
                CategoryComboBox.Items.Add(cat);
            }

            if (_isEditing && _packageToEdit != null)
            {
                HeaderTitleText.Text = "Editar Software de la Nube";
                HeaderSubtitleText.Text = $"Modifica los enlaces, la categoría, el logo y la información de '{_packageToEdit.Name}'.";
                SaveButton.Content = "Guardar Cambios";

                NameTextBox.Text = _packageToEdit.Name;
                CategoryComboBox.Text = _packageToEdit.Category;
                DirectUrlTextBox.Text = _packageToEdit.DirectUrl ?? "";
                Sha256TextBox.Text = _packageToEdit.Sha256 ?? "";
                WingetIdTextBox.Text = _packageToEdit.WingetId ?? "";
                IsPortableCheckBox.IsChecked = _packageToEdit.IsPortable;
                DescriptionTextBox.Text = _packageToEdit.Description;

                _workingBase64 = _packageToEdit.CustomLogoBase64;
                UpdateLogoPreview(_packageToEdit.DisplayLogo ?? IconHelper.GetCloudLogo(_packageToEdit));

                if (!string.IsNullOrWhiteSpace(_workingBase64))
                {
                    LogoStatusText.Text = "Logo personalizado (Base64 guardado)";
                }
                else
                {
                    LogoStatusText.Text = "Logo oficial predeterminado";
                }
            }
            else
            {
                HeaderTitleText.Text = "Añadir Software a la Nube";
                HeaderSubtitleText.Text = "Agrega una nueva aplicación al catálogo en la nube con su enlace de descarga e icono.";
                SaveButton.Content = "Añadir Programa";

                CategoryComboBox.SelectedItem = "Utilidades";
                CategoryComboBox.Text = "Utilidades";
                IsPortableCheckBox.IsChecked = false;
                LogoStatusText.Text = "Sin logo (se usará símbolo predeterminado)";
                UpdateLogoPreview(null);
            }
        }

        private void UpdateLogoPreview(ImageSource? logo)
        {
            if (logo != null)
            {
                PreviewLogoImage.Source = logo;
                PreviewLogoImage.Visibility = Visibility.Visible;
                PreviewFallbackSymbol.Visibility = Visibility.Collapsed;
            }
            else
            {
                PreviewLogoImage.Source = null;
                PreviewLogoImage.Visibility = Visibility.Collapsed;
                PreviewFallbackSymbol.Visibility = Visibility.Visible;
            }
        }

        private void NameTextBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            // Si es un paquete nuevo y no tiene logo personalizado, intentar cargar logo sugerido por nombre
            if (!_isEditing && string.IsNullOrWhiteSpace(_workingBase64))
            {
                string cleanId = VersionService.CanonicalizeName(NameTextBox.Text?.Trim() ?? "");
                if (!string.IsNullOrWhiteSpace(cleanId))
                {
                    var suggestedLogo = IconHelper.GetCloudLogo(cleanId, null);
                    if (suggestedLogo != null)
                    {
                        UpdateLogoPreview(suggestedLogo);
                        LogoStatusText.Text = "Logo oficial detectado automáticamente";
                        return;
                    }
                }
                UpdateLogoPreview(null);
                LogoStatusText.Text = "Sin logo (se usará símbolo predeterminado)";
            }
        }

        private void ChangeLogoBtn_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = "Seleccionar Icono o Logo para el Programa",
                Filter = "Archivos de imagen e iconos (*.png;*.jpg;*.jpeg;*.ico;*.exe)|*.png;*.jpg;*.jpeg;*.ico;*.exe|Imágenes PNG/JPG (*.png;*.jpg)|*.png;*.jpg|Iconos y Ejecutables (*.ico;*.exe)|*.ico;*.exe|Todos los archivos (*.*)|*.*"
            };

            if (openFileDialog.ShowDialog(this) == true)
            {
                try
                {
                    string? b64 = IconHelper.ConvertToOptimizedBase64(openFileDialog.FileName, 48);
                    if (!string.IsNullOrEmpty(b64))
                    {
                        _workingBase64 = b64;
                        _isCustomLogoModified = true;

                        var newImg = IconHelper.GetCloudLogo("temp_preview", _workingBase64);
                        UpdateLogoPreview(newImg);
                        LogoStatusText.Text = "Logo personalizado cargado (Base64)";
                    }
                    else
                    {
                        MessageBox.Show(this, "No se pudo procesar la imagen seleccionada.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Error al cargar la imagen: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ResetLogoBtn_Click(object sender, RoutedEventArgs e)
        {
            _workingBase64 = null;
            _isCustomLogoModified = true;

            if (_isEditing && _packageToEdit != null)
            {
                var officialLogo = IconHelper.GetCloudLogo(_packageToEdit.Id, null);
                UpdateLogoPreview(officialLogo);
                LogoStatusText.Text = "Logo oficial predeterminado";
            }
            else
            {
                UpdateLogoPreview(null);
                LogoStatusText.Text = "Sin logo (se usará símbolo predeterminado)";
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            string name = NameTextBox.Text?.Trim() ?? "";
            string category = CategoryComboBox.Text?.Trim() ?? "";
            string directUrl = DirectUrlTextBox.Text?.Trim() ?? "";
            string sha = Sha256TextBox.Text?.Trim() ?? "";
            string wingetId = WingetIdTextBox.Text?.Trim() ?? "";
            string desc = DescriptionTextBox.Text?.Trim() ?? "";
            bool isPortable = IsPortableCheckBox.IsChecked == true;

            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Por favor ingresa un nombre para el programa.", "Campo Requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
                NameTextBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(category))
            {
                MessageBox.Show(this, "Por favor asigna o escribe una categoría.", "Campo Requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
                CategoryComboBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(directUrl) && string.IsNullOrWhiteSpace(wingetId))
            {
                MessageBox.Show(this, "Debes proporcionar al menos una URL de descarga directa o un ID de WinGet para que el programa pueda descargarse o instalarse.", "Enlace Requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
                DirectUrlTextBox.Focus();
                return;
            }

            if (!string.IsNullOrWhiteSpace(directUrl) && !SecurityValidatorService.IsValidHttpUrl(directUrl))
            {
                MessageBox.Show(this, "La URL de descarga directa debe ser un enlace HTTP o HTTPS válido (ej: https://servidor.com/archivo.exe).", "URL Inválida", MessageBoxButton.OK, MessageBoxImage.Warning);
                DirectUrlTextBox.Focus();
                return;
            }

            if (!string.IsNullOrWhiteSpace(sha) && !SecurityValidatorService.IsValidSha256List(sha))
            {
                MessageBox.Show(this, "El hash SHA-256 debe tener exactamente 64 caracteres hexadecimales (0-9, a-f).", "Hash SHA-256 Inválido", MessageBoxButton.OK, MessageBoxImage.Warning);
                Sha256TextBox.Focus();
                return;
            }

            if (!string.IsNullOrWhiteSpace(wingetId) && !SecurityValidatorService.IsValidWingetId(wingetId))
            {
                MessageBox.Show(this, "El ID de WinGet contiene caracteres no permitidos. Usa el formato oficial (ej: VideoLAN.VLC).", "ID de WinGet Inválido", MessageBoxButton.OK, MessageBoxImage.Warning);
                WingetIdTextBox.Focus();
                return;
            }

            if (_isEditing && _packageToEdit != null)
            {
                _packageToEdit.Name = name;
                _packageToEdit.Category = category;
                _packageToEdit.DirectUrl = !string.IsNullOrWhiteSpace(directUrl) ? directUrl : null;
                _packageToEdit.Sha256 = !string.IsNullOrWhiteSpace(sha) ? sha : null;
                _packageToEdit.WingetId = !string.IsNullOrWhiteSpace(wingetId) ? wingetId : null;
                _packageToEdit.Description = desc;
                _packageToEdit.IsPortable = isPortable;

                // Recalcular extensión y FileName en base a la URL modificada
                string ext = ".exe";
                if (!string.IsNullOrWhiteSpace(directUrl))
                {
                    ext = ExtractExtension(directUrl);
                }
                else if (!string.IsNullOrWhiteSpace(_packageToEdit.FileName))
                {
                    ext = ExtractExtension(_packageToEdit.FileName);
                }

                string baseName = !string.IsNullOrWhiteSpace(_packageToEdit.FileName)
                    ? Path.GetFileNameWithoutExtension(_packageToEdit.FileName)
                    : (!string.IsNullOrWhiteSpace(_packageToEdit.Id) ? _packageToEdit.Id : VersionService.CanonicalizeName(name));

                if (string.IsNullOrWhiteSpace(baseName)) baseName = "app";

                _packageToEdit.FileName = $"{baseName}{ext}";
                _packageToEdit.IconSymbol = isPortable ? "FolderZip24" : "Globe24";

                if (_isCustomLogoModified)
                {
                    _packageToEdit.CustomLogoBase64 = _workingBase64;
                    _packageToEdit.DisplayLogo = IconHelper.GetCloudLogo(_packageToEdit);
                }

                ResultPackage = _packageToEdit;
            }
            else
            {
                string id = VersionService.CanonicalizeName(name);
                if (string.IsNullOrWhiteSpace(id)) id = $"app_{Guid.NewGuid():N}".Substring(0, 8);

                string ext = ExtractExtension(directUrl);

                var newPkg = new CloudPackageItem
                {
                    Id = id,
                    Name = name,
                    Category = category,
                    DirectUrl = !string.IsNullOrWhiteSpace(directUrl) ? directUrl : null,
                    Sha256 = !string.IsNullOrWhiteSpace(sha) ? sha : null,
                    WingetId = !string.IsNullOrWhiteSpace(wingetId) ? wingetId : null,
                    FileName = $"{id}{ext}",
                    Description = desc,
                    IsPortable = isPortable,
                    IsEssential = false,
                    IconSymbol = isPortable ? "FolderZip24" : "Globe24",
                    CustomLogoBase64 = _workingBase64
                };

                newPkg.DisplayLogo = IconHelper.GetCloudLogo(newPkg);
                ResultPackage = newPkg;
            }

            DialogResult = true;
            Close();
        }

        private static string ExtractExtension(string? urlOrPath)
        {
            if (string.IsNullOrWhiteSpace(urlOrPath)) return ".exe";
            try
            {
                if (Uri.TryCreate(urlOrPath, UriKind.Absolute, out var uri))
                {
                    string pathOnly = uri.AbsolutePath;
                    string ext = Path.GetExtension(pathOnly);
                    if (!string.IsNullOrEmpty(ext) && ext.Length <= 5)
                    {
                        return ext.ToLowerInvariant();
                    }
                }
                else
                {
                    string ext = Path.GetExtension(urlOrPath);
                    if (!string.IsNullOrEmpty(ext) && ext.Length <= 5)
                    {
                        return ext.ToLowerInvariant();
                    }
                }
            }
            catch { }
            return ".exe";
        }
    }
}
