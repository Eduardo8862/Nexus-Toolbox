using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using NexusTools.Models;
using NexusTools.Services;
using Wpf.Ui.Controls;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace NexusTools.Views
{
    public partial class CompanionTextEditorDialog : FluentWindow
    {
        private readonly ToolItem _tool;
        private string _currentTxtFullPath;

        public bool SavedChanges { get; private set; }

        public CompanionTextEditorDialog(ToolItem tool)
        {
            InitializeComponent();
            _tool = tool;
            _currentTxtFullPath = CompanionService.GetOrCreateDefaultTxtPath(tool);

            ToolTitleText.Text = $"Licencias / Notas — {tool.Name}";
            LoadFileContent();
        }

        private void LoadFileContent()
        {
            FilePathText.Text = PortableManager.GetRelativePath(_currentTxtFullPath);
            try
            {
                if (File.Exists(_currentTxtFullPath))
                {
                    ContentTextBox.Text = File.ReadAllText(_currentTxtFullPath, Encoding.UTF8);
                }
                else
                {
                    ContentTextBox.Text = "";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"No se pudo leer el archivo:\n{ex.Message}", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BrowseTxtBtn_Click(object sender, RoutedEventArgs e)
        {
            string? initialDir = Path.GetDirectoryName(_currentTxtFullPath);
            var ofd = new OpenFileDialog
            {
                Title = $"Seleccionar archivo .txt de licencias o notas para '{_tool.Name}'",
                Filter = "Archivos de texto (*.txt;*.log;*.ini;*.md)|*.txt;*.log;*.ini;*.md|Todos los archivos (*.*)|*.*",
                InitialDirectory = (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
                    ? initialDir
                    : PortableManager.PortableDirectory
            };

            if (ofd.ShowDialog(this) == true)
            {
                _currentTxtFullPath = ofd.FileName;
                _tool.CompanionTxtPath = PortableManager.IsInsideBase(_currentTxtFullPath)
                    ? PortableManager.GetRelativePath(_currentTxtFullPath)
                    : _currentTxtFullPath;
                SavedChanges = true;
                LoadFileContent();
            }
        }

        private void OpenInNotepadBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? dir = Path.GetDirectoryName(_currentTxtFullPath);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(_currentTxtFullPath, ContentTextBox.Text ?? "", Encoding.UTF8);
                SavedChanges = true;

                Process.Start(new ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    Arguments = $"\"{_currentTxtFullPath}\"",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al abrir en el Bloc de notas:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CopyAllBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string textToCopy = !string.IsNullOrEmpty(ContentTextBox.SelectedText)
                    ? ContentTextBox.SelectedText
                    : (ContentTextBox.Text ?? "");

                if (!string.IsNullOrEmpty(textToCopy))
                {
                    Clipboard.SetText(textToCopy);
                    StatusFeedbackText.Text = "✓ Contenido copiado al portapapeles";
                }
            }
            catch { }
        }

        private void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? dir = Path.GetDirectoryName(_currentTxtFullPath);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(_currentTxtFullPath, ContentTextBox.Text ?? "", Encoding.UTF8);
                _tool.CompanionTxtPath = PortableManager.IsInsideBase(_currentTxtFullPath)
                    ? PortableManager.GetRelativePath(_currentTxtFullPath)
                    : _currentTxtFullPath;
                _tool.RefreshCompanionStatus();

                SavedChanges = true;
                DialogResult = true;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al guardar el archivo .txt:\n{ex.Message}", "Error al guardar", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void UnlinkTxtBtn_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(this,
                $"¿Deseas desvincular este archivo de texto de '{_tool.Name}'?\n\nEl archivo .txt permanecerá en tu memoria USB, pero ya no se abrirá automáticamente al iniciar el programa.",
                "Desvincular archivo de notas / licencias",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm == System.Windows.MessageBoxResult.Yes)
            {
                _tool.CompanionTxtPath = "none";
                _tool.RefreshCompanionStatus();
                SavedChanges = true;
                DialogResult = true;
                Close();
            }
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}

