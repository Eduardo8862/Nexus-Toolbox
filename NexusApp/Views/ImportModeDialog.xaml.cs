using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using NexusTools.Services;
using Wpf.Ui.Controls;

namespace NexusTools.Views
{
    public enum ImportChoice
    {
        SingleFile,
        FullFolder,
        ExternalPath,
        Cancelled
    }

    public partial class ImportModeDialog : FluentWindow
    {
        public ImportChoice Choice { get; private set; } = ImportChoice.Cancelled;

        public ImportModeDialog(string filePath)
        {
            InitializeComponent();

            string fileName = Path.GetFileName(filePath);
            string sourceDir = Path.GetDirectoryName(filePath) ?? "";
            string folderName = new DirectoryInfo(sourceDir).Name;
            bool isGeneric = PortableManager.IsGenericOrSystemFolder(sourceDir);
            bool isIso = filePath.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || filePath.EndsWith(".img", StringComparison.OrdinalIgnoreCase);

            FileSubtitleTextBlock.Text = $"Archivo: {fileName}\nCarpeta origen: {sourceDir}";

            string destDir = Path.Combine(PortableManager.PortableDirectory, folderName);
            bool alreadyInPortable = Directory.Exists(destDir);

            if (isGeneric || isIso)
            {
                FullFolderCard.Opacity = 0.45;
                FullFolderCard.Cursor = Cursors.No;
                FolderNameTitleTextBlock.Text = isIso ? "Copiar carpeta completa (No recomendado para ISO/IMG)" : "Copiar carpeta completa (No disponible)";
                FolderDetailsTextBlock.Text = isIso
                    ? "Las imágenes de disco (ISO / IMG) son archivos individuales y de gran tamaño. Es recomendable vincular o copiar solo la imagen seleccionada."
                    : $"La carpeta origen '{folderName}' es un directorio general del sistema (ej: Descargas, Escritorio o raíz del disco) y no se debe copiar por completo.";
            }
            else if (alreadyInPortable)
            {
                FolderAlreadyExistsBadge.Visibility = Visibility.Visible;
                FolderNameTitleTextBlock.Text = $"Vincular a la carpeta existente '{folderName}'";
                FolderDetailsTextBlock.Text = $"La carpeta '{folderName}' ya se encuentra dentro de PortableApps. No se duplicarán archivos ni espacio en disco; este ejecutable compartirá la misma carpeta.";
            }
            else
            {
                var stats = PortableManager.GetFolderStats(sourceDir);
                double sizeMB = stats.TotalBytes / (1024.0 * 1024.0);

                FolderNameTitleTextBlock.Text = $"Copiar la carpeta completa '{folderName}'";
                FolderDetailsTextBlock.Text = $"Copia los {stats.FileCount} archivos ({sizeMB:F1} MB) de esta herramienta a 'PortableApps\\{folderName}'.";
            }
        }

        private readonly DateTime _openedAt = DateTime.UtcNow;
        private object? _mouseDownSource;

        private void OnCardMouseDown(object sender, MouseButtonEventArgs e)
        {
            // Si el diálogo acaba de abrirse (ej. usuario hizo doble clic en el explorador de archivos), ignorar
            if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < 350)
            {
                e.Handled = true;
                return;
            }
            _mouseDownSource = sender;
        }

        private void SingleFileCard_Click(object sender, MouseButtonEventArgs e)
        {
            if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < 350 || _mouseDownSource != sender)
            {
                _mouseDownSource = null;
                return;
            }
            _mouseDownSource = null;

            Choice = ImportChoice.SingleFile;
            DialogResult = true;
            Close();
        }

        private void FullFolderCard_Click(object sender, MouseButtonEventArgs e)
        {
            if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < 350 || _mouseDownSource != sender)
            {
                _mouseDownSource = null;
                return;
            }
            _mouseDownSource = null;

            if (FullFolderCard.Opacity < 0.8) // Está deshabilitado por ser carpeta genérica
                return;

            Choice = ImportChoice.FullFolder;
            DialogResult = true;
            Close();
        }

        private void ExternalPathCard_Click(object sender, MouseButtonEventArgs e)
        {
            if ((DateTime.UtcNow - _openedAt).TotalMilliseconds < 350 || _mouseDownSource != sender)
            {
                _mouseDownSource = null;
                return;
            }
            _mouseDownSource = null;

            Choice = ImportChoice.ExternalPath;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            Choice = ImportChoice.Cancelled;
            DialogResult = false;
            Close();
        }
    }
}
