using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using NexusTools.Models;
using NexusTools.Services;
using Wpf.Ui.Controls;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace NexusTools.Views
{
    public partial class AddEditToolDialog : FluentWindow
    {
        public ToolItem ResultItem { get; private set; } = new ToolItem();

        public AddEditToolDialog(ToolItem? itemToEdit = null, string? defaultCategory = null)
        {
            InitializeComponent();

            var categories = ConfigService.LoadCategories();
            CategoryComboBox.Items.Clear();
            foreach (var cat in categories)
            {
                CategoryComboBox.Items.Add(cat);
            }

            if (itemToEdit != null)
            {
                TitleTextBlock.Text = "Editar Herramienta";
                NameTextBox.Text = itemToEdit.Name;
                CommandTextBox.Text = itemToEdit.Command;
                Command32TextBox.Text = itemToEdit.Command32 ?? "";
                CategoryComboBox.Text = itemToEdit.Category;
                DescriptionTextBox.Text = itemToEdit.Description ?? "";
                bool txtIsDisabled = string.Equals(itemToEdit.CompanionTxtPath, "none", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(itemToEdit.CompanionTxtPath, "ninguno", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(itemToEdit.CompanionTxtPath, "desactivado", StringComparison.OrdinalIgnoreCase);

                bool folderIsDisabled = string.Equals(itemToEdit.CompanionFolderPath, "none", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(itemToEdit.CompanionFolderPath, "ninguno", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(itemToEdit.CompanionFolderPath, "desactivado", StringComparison.OrdinalIgnoreCase);

                CompanionTxtTextBox.Text = txtIsDisabled ? "" : (itemToEdit.CompanionTxtPath ?? (CompanionService.GetCompanionTextFile(itemToEdit) is string autoTxt ? PortableManager.GetRelativePath(autoTxt) : ""));
                CompanionFolderTextBox.Text = folderIsDisabled ? "" : (itemToEdit.CompanionFolderPath ?? (CompanionService.GetCompanionFolder(itemToEdit) is string autoDir ? PortableManager.GetRelativePath(autoDir) : ""));
                IgnoreUpdatesCheckBox.IsChecked = itemToEdit.IgnoreUpdates;
                ResultItem.Icon = itemToEdit.Icon;

                SelectArchitectureOption(itemToEdit.Architecture);
            }
            else
            {
                ArchitectureComboBox.SelectedIndex = 0; // Auto (Detectar)

                if (!string.IsNullOrWhiteSpace(defaultCategory) && !defaultCategory.Equals("Todas", StringComparison.OrdinalIgnoreCase))
                {
                    if (!CategoryComboBox.Items.Contains(defaultCategory))
                    {
                        CategoryComboBox.Items.Add(defaultCategory);
                    }
                    CategoryComboBox.SelectedItem = defaultCategory;
                    CategoryComboBox.Text = defaultCategory;
                }
                else
                {
                    var generalItem = CategoryComboBox.Items.Cast<object>().FirstOrDefault(x => string.Equals(x?.ToString(), "General", StringComparison.OrdinalIgnoreCase));
                    if (generalItem != null)
                    {
                        CategoryComboBox.SelectedItem = generalItem;
                    }
                    else if (CategoryComboBox.Items.Count > 0)
                    {
                        CategoryComboBox.SelectedIndex = 0;
                    }
                }
            }
        }

        private async void BrowseFileButton_Click(object sender, RoutedEventArgs e)
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = "Seleccionar Archivo Ejecutable, Script o Imagen de Disco",
                Filter = "Todos los compatibles (*.exe;*.ps1;*.bat;*.cmd;*.iso;*.img)|*.exe;*.ps1;*.bat;*.cmd;*.iso;*.img|Ejecutables y Scripts (*.exe;*.ps1;*.bat;*.cmd)|*.exe;*.ps1;*.bat;*.cmd|Imágenes de Disco (*.iso;*.img)|*.iso;*.img|Todos los archivos (*.*)|*.*"
            };

            if (openFileDialog.ShowDialog(this) == true)
            {
                string selectedPath = openFileDialog.FileName;

                // Si está dentro de la carpeta portable de NexusTools
                if (PortableManager.IsInsideBase(selectedPath))
                {
                    CommandTextBox.Text = PortableManager.GetRelativePath(selectedPath);
                }
                else
                {
                    // Pequeña pausa para permitir que el sistema operativo procese y vacíe los eventos de clic del diálogo de archivos
                    await Task.Delay(150);

                    // Abrir el diálogo moderno de opciones de importación
                    var importDialog = new ImportModeDialog(selectedPath) { Owner = this };
                    if (importDialog.ShowDialog() == true)
                    {
                        try
                        {
                            SetLoadingState(true);
                            string selectedCat = string.IsNullOrWhiteSpace(CategoryComboBox.Text) ? "General" : CategoryComboBox.Text.Trim();

                            if (importDialog.Choice == ImportChoice.SingleFile)
                            {
                                string rel = await PortableManager.ImportSingleFileAsync(selectedPath, selectedCat);
                                CommandTextBox.Text = rel;
                            }
                            else if (importDialog.Choice == ImportChoice.FullFolder)
                            {
                                var (rel, rep) = await PortableManager.ImportFolderAsync(selectedPath, cleanOrphans: false, selectedCat);
                                CommandTextBox.Text = rel;
                                if (rep.HasErrors)
                                {
                                    string sampleErrors = string.Join("\n", rep.Errors.Take(3));
                                    if (rep.Errors.Count > 3) sampleErrors += $"\n... y {rep.Errors.Count - 3} advertencia(s) más.";
                                    MessageBox.Show(this, $"La importación finalizó con advertencias ({rep.Errors.Count} archivo(s) con error):\n\n{sampleErrors}\n\nLos demás archivos se copiaron correctamente.", "Advertencia", MessageBoxButton.OK, MessageBoxImage.Warning);
                                }
                            }
                            else if (importDialog.Choice == ImportChoice.ExternalPath)
                            {
                                if (Path.GetPathRoot(selectedPath)?.Equals(Path.GetPathRoot(PortableManager.BaseDirectory), StringComparison.OrdinalIgnoreCase) == true)
                                {
                                    CommandTextBox.Text = PortableManager.GetRelativePath(selectedPath);
                                }
                                else
                                {
                                    CommandTextBox.Text = selectedPath;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(this, $"Error durante la importación: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                            return;
                        }
                        finally
                        {
                            SetLoadingState(false);
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                {
                    NameTextBox.Text = Path.GetFileNameWithoutExtension(selectedPath);
                }

                // Detección automática de arquitectura y búsqueda de pareja dual (x32/x64)
                AutoDetectAndApplyArchitecture(CommandTextBox.Text);
            }
        }

        private async void BrowseFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var folderDialog = new OpenFolderDialog
            {
                Title = "Seleccionar Carpeta Completa del Programa"
            };

            if (folderDialog.ShowDialog(this) == true)
            {
                string selectedFolder = folderDialog.FolderName;

                if (PortableManager.IsInsideBase(selectedFolder))
                {
                    SelectExecutableFromFolder(selectedFolder);
                    AutoDetectAndApplyArchitecture(CommandTextBox.Text);
                    return;
                }

                // Evitar copiar carpetas de sistema completas
                if (PortableManager.IsGenericOrSystemFolder(selectedFolder))
                {
                    MessageBox.Show(
                        this,
                        "La carpeta seleccionada es un directorio general del sistema (como Descargas o Escritorio).\n\n" +
                        "Por favor selecciona la carpeta específica del programa o usa el botón 'Archivo...'.",
                        "Directorio no permitido",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                string folderName = new DirectoryInfo(selectedFolder).Name;
                string selectedCat = string.IsNullOrWhiteSpace(CategoryComboBox.Text) ? "General" : CategoryComboBox.Text.Trim();
                string catDir = PortableManager.GetCategoryDirectory(selectedCat);
                var stats = PortableManager.GetFolderStats(selectedFolder);
                double sizeMB = stats.TotalBytes / (1024.0 * 1024.0);

                string destDirCheck = Path.Combine(catDir, folderName);
                bool alreadyExists = Directory.Exists(destDirCheck);

                string title = alreadyExists ? "Actualizar / Reemplazar Carpeta" : "Importar Carpeta";
                string prompt = alreadyExists
                    ? $"La carpeta '{folderName}' ya existe en PortableApps\\{PortableManager.SanitizeCategoryName(selectedCat)}.\n\n" +
                      $"• Archivos en origen: {stats.FileCount} ({sizeMB:F1} MB)\n\n" +
                      $"¿Deseas sincronizarla y actualizar/reemplazar todos sus ejecutables y dependencias?"
                    : $"¿Deseas importar la carpeta completa '{folderName}'?\n\n" +
                      $"• Contenido: {stats.FileCount} archivos ({sizeMB:F1} MB)\n" +
                      $"• Destino: PortableApps\\{PortableManager.SanitizeCategoryName(selectedCat)}\\{folderName}\\\n\n" +
                      $"NexusToolbox copiará la carpeta y te permitirá elegir el ejecutable que debe iniciarse.";

                var confirm = MessageBox.Show(
                    this,
                    prompt,
                    title,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm == MessageBoxResult.Yes)
                {
                    try
                    {
                        SetLoadingState(true);
                        var (relFolder, mainExe, report) = await PortableManager.ImportDedicatedFolderDirectAsync(selectedFolder, cleanOrphans: alreadyExists, selectedCat);
                        string destDir = Path.Combine(catDir, folderName);

                        if (report.HasErrors)
                        {
                            string sampleErrors = string.Join("\n", report.Errors.Take(3));
                            if (report.Errors.Count > 3) sampleErrors += $"\n... y {report.Errors.Count - 3} advertencia(s) adicionales.";
                            MessageBox.Show(
                                this,
                                $"La sincronización de la carpeta finalizó con advertencias ({report.Errors.Count} archivo(s) con errores):\n\n{sampleErrors}\n\nLos demás archivos ({report.CopiedCount}) se sincronizaron con éxito.",
                                "Advertencia de sincronización",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                        }

                        SelectExecutableFromFolder(destDir);
                        AutoDetectAndApplyArchitecture(CommandTextBox.Text);

                        if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                        {
                            NameTextBox.Text = folderName;
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, $"Error al importar la carpeta: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally
                    {
                        SetLoadingState(false);
                    }
                }
            }
        }

        private void SelectExecutableFromFolder(string folderPath)
        {
            try
            {
                string folderName = new DirectoryInfo(folderPath).Name;
                var exes = Directory.GetFiles(folderPath, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length == 0)
                {
                    exes = Directory.GetFiles(folderPath, "*.exe", SearchOption.AllDirectories);
                }

                // Si no hay archivos .exe, buscar scripts ejecutables (.bat, .cmd, .ps1)
                if (exes.Length == 0)
                {
                    var scripts = Directory.GetFiles(folderPath, "*.bat", SearchOption.TopDirectoryOnly)
                        .Concat(Directory.GetFiles(folderPath, "*.cmd", SearchOption.TopDirectoryOnly))
                        .Concat(Directory.GetFiles(folderPath, "*.ps1", SearchOption.TopDirectoryOnly))
                        .ToArray();

                    if (scripts.Length == 0)
                    {
                        scripts = Directory.GetFiles(folderPath, "*.bat", SearchOption.AllDirectories)
                            .Concat(Directory.GetFiles(folderPath, "*.cmd", SearchOption.AllDirectories))
                            .Concat(Directory.GetFiles(folderPath, "*.ps1", SearchOption.AllDirectories))
                            .ToArray();
                    }

                    if (scripts.Length > 0)
                    {
                        exes = scripts;
                    }
                }

                if (exes.Length > 1)
                {
                    // Comprobar primero si la carpeta tiene una pareja x64 / x32
                    var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(folderPath);
                    if (p64 != null && p32 != null)
                    {
                        CommandTextBox.Text = p64;
                        Command32TextBox.Text = p32;
                        SelectArchitectureOption("Dual");
                        if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                        {
                            NameTextBox.Text = folderName;
                        }
                        return;
                    }

                    // Hay múltiples ejecutables o scripts: mostrar diálogo interactivo para que el usuario elija
                    var selectDialog = new SelectExeDialog(exes.ToList()) { Owner = this };
                    if (selectDialog.ShowDialog() == true && !string.IsNullOrEmpty(selectDialog.SelectedRelativePath))
                    {
                        CommandTextBox.Text = selectDialog.SelectedRelativePath;
                        if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                        {
                            NameTextBox.Text = selectDialog.SelectedName ?? folderName;
                        }
                    }
                    else
                    {
                        // Si cancela la selección específica, asignar el ejecutable principal detectado
                        string? best = ProcessRunner.FindExecutableInFolder(folderPath);
                        CommandTextBox.Text = best != null ? PortableManager.GetRelativePath(best) : PortableManager.GetRelativePath(folderPath);
                    }
                }
                else if (exes.Length == 1)
                {
                    // Solo hay un ejecutable: seleccionarlo automáticamente
                    CommandTextBox.Text = PortableManager.GetRelativePath(exes[0]);
                    if (string.IsNullOrWhiteSpace(NameTextBox.Text))
                    {
                        NameTextBox.Text = Path.GetFileNameWithoutExtension(exes[0]);
                    }
                }
                else
                {
                    MessageBox.Show(this, "No se encontró ningún archivo ejecutable (.exe, .bat, .cmd, .ps1) en esta carpeta.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Information);
                    CommandTextBox.Text = PortableManager.GetRelativePath(folderPath);
                }

                AutoDetectAndApplyArchitecture(CommandTextBox.Text);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al escanear ejecutables en la carpeta: {ex.Message}", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                CommandTextBox.Text = PortableManager.GetRelativePath(folderPath);
            }
        }

        private void SetLoadingState(bool isLoading)
        {
            Mouse.OverrideCursor = isLoading ? Cursors.Wait : null;
            BrowseFileButton.IsEnabled = !isLoading;
            BrowseFolderButton.IsEnabled = !isLoading;
            SaveButton.IsEnabled = !isLoading;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            string name = NameTextBox.Text?.Trim() ?? "";
            string cmd = CommandTextBox.Text?.Trim() ?? "";
            string cmd32 = Command32TextBox.Text?.Trim() ?? "";
            string cat = CategoryComboBox.Text?.Trim() ?? "General";
            string desc = DescriptionTextBox.Text?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Por favor introduce un nombre para la herramienta.", "Campo requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
                NameTextBox.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(cmd))
            {
                MessageBox.Show(this, "Por favor introduce un comando o ruta válida.", "Campo requerido", MessageBoxButton.OK, MessageBoxImage.Warning);
                CommandTextBox.Focus();
                return;
            }

            string finalCat = string.IsNullOrWhiteSpace(cat) ? "General" : cat;
            ConfigService.AddCategory(finalCat);

            string? archChoice = GetSelectedArchitectureTag();
            if (!string.IsNullOrWhiteSpace(cmd32))
            {
                archChoice = "Dual";
            }
            else if (string.IsNullOrWhiteSpace(archChoice))
            {
                // Auto detectar y buscar pareja dual si no se especificó manualmente
                var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(cmd);
                if (p64 != null && p32 != null)
                {
                    archChoice = "Dual";
                    cmd = p64;
                    cmd32 = p32;
                }
                else
                {
                    archChoice = BinaryArchitectureHelper.DetectArchitecture(cmd);
                }
            }

            string companionTxt = CompanionTxtTextBox.Text?.Trim() ?? "";
            string companionFolder = CompanionFolderTextBox.Text?.Trim() ?? "";

            ResultItem.Name = name;
            ResultItem.Command = cmd;
            ResultItem.Command32 = string.IsNullOrWhiteSpace(cmd32) ? null : cmd32;
            ResultItem.Architecture = archChoice;
            ResultItem.Category = finalCat;
            ResultItem.Description = string.IsNullOrWhiteSpace(desc) ? null : desc;

            // Si el campo quedó vacío o se indicó "none/ninguno", se asigna "none" para que la auto-detección no lo vuelva a forzar
            ResultItem.CompanionTxtPath = (string.IsNullOrWhiteSpace(companionTxt) || companionTxt.Equals("none", StringComparison.OrdinalIgnoreCase) || companionTxt.Equals("ninguno", StringComparison.OrdinalIgnoreCase))
                ? "none"
                : companionTxt;

            ResultItem.CompanionFolderPath = (string.IsNullOrWhiteSpace(companionFolder) || companionFolder.Equals("none", StringComparison.OrdinalIgnoreCase) || companionFolder.Equals("ninguno", StringComparison.OrdinalIgnoreCase))
                ? "none"
                : companionFolder;

            ResultItem.IgnoreUpdates = IgnoreUpdatesCheckBox.IsChecked == true;

            DialogResult = true;
            Close();
        }

        private void BrowseCompanionTxtButton_Click(object sender, RoutedEventArgs e)
        {
            var ofd = new OpenFileDialog
            {
                Title = "Seleccionar archivo .txt de licencias o instrucciones",
                Filter = "Archivos de texto (*.txt;*.ini;*.md;*.log)|*.txt;*.ini;*.md;*.log|Todos los archivos (*.*)|*.*",
                InitialDirectory = PortableManager.PortableDirectory
            };

            if (ofd.ShowDialog(this) == true)
            {
                CompanionTxtTextBox.Text = PortableManager.IsInsideBase(ofd.FileName)
                    ? PortableManager.GetRelativePath(ofd.FileName)
                    : ofd.FileName;
            }
        }

        private void BrowseCompanionFolderButton_Click(object sender, RoutedEventArgs e)
        {
            var fd = new OpenFolderDialog
            {
                Title = "Seleccionar carpeta de archivos complementarios (ej. archivos a copiar de Kyocera)",
                InitialDirectory = PortableManager.PortableDirectory
            };

            if (fd.ShowDialog(this) == true)
            {
                CompanionFolderTextBox.Text = PortableManager.IsInsideBase(fd.FolderName)
                    ? PortableManager.GetRelativePath(fd.FolderName)
                    : fd.FolderName;
            }
        }

        private void ClearCompanionTxtButton_Click(object sender, RoutedEventArgs e)
        {
            CompanionTxtTextBox.Text = "";
        }

        private void ClearCompanionFolderButton_Click(object sender, RoutedEventArgs e)
        {
            CompanionFolderTextBox.Text = "";
        }

        private void CommandTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (ArchitectureComboBox.SelectedIndex <= 0 && !string.IsNullOrWhiteSpace(CommandTextBox.Text))
            {
                AutoDetectAndApplyArchitecture(CommandTextBox.Text);
            }
        }

        private void AutoDetectAndApplyArchitecture(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(path);
            if (p64 != null && p32 != null)
            {
                SelectArchitectureOption("Dual");
                CommandTextBox.Text = p64;
                Command32TextBox.Text = p32;
            }
            else
            {
                string? detectedArch = BinaryArchitectureHelper.DetectArchitecture(path);
                SelectArchitectureOption(detectedArch);
            }
        }

        private void SelectArchitectureOption(string? arch)
        {
            if (string.IsNullOrWhiteSpace(arch))
            {
                ArchitectureComboBox.SelectedIndex = 0;
                return;
            }

            foreach (var item in ArchitectureComboBox.Items)
            {
                if (item is System.Windows.Controls.ComboBoxItem cbi && cbi.Tag is string tag)
                {
                    if (string.Equals(tag, arch, StringComparison.OrdinalIgnoreCase))
                    {
                        ArchitectureComboBox.SelectedItem = cbi;
                        return;
                    }
                }
            }

            ArchitectureComboBox.SelectedIndex = 0;
        }

        private string? GetSelectedArchitectureTag()
        {
            if (ArchitectureComboBox.SelectedItem is System.Windows.Controls.ComboBoxItem cbi && cbi.Tag is string tag && !string.IsNullOrWhiteSpace(tag))
            {
                return tag;
            }
            return null;
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
