using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NexusTools.Services;
using Wpf.Ui.Controls;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace NexusTools.Views
{
    public class ExeOptionItem
    {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string RelativePath { get; set; } = "";
        public string SizeText { get; set; } = "";
        public ImageSource? Icon { get; set; }
    }

    public partial class SelectExeDialog : FluentWindow
    {
        public string? SelectedRelativePath { get; private set; }
        public string? SelectedName { get; private set; }

        public SelectExeDialog(List<string> exeFiles)
        {
            InitializeComponent();

            var list = new List<ExeOptionItem>();
            foreach (var path in exeFiles)
            {
                try
                {
                    var fi = new FileInfo(path);
                    double mb = fi.Length / (1024.0 * 1024.0);
                    string size = mb >= 1.0 ? $"{mb:F1} MB" : $"{fi.Length / 1024.0:F0} KB";

                    list.Add(new ExeOptionItem
                    {
                        Name = fi.Name,
                        FullPath = path,
                        RelativePath = PortableManager.GetRelativePath(path),
                        SizeText = size,
                        Icon = IconHelper.ExtractFromFile(path)
                    });
                }
                catch { }
            }

            ExeListBox.ItemsSource = list;
            if (list.Count > 0)
            {
                ExeListBox.SelectedIndex = 0;
            }
        }

        private void ExeListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ConfirmSelection();
        }

        private void SelectButton_Click(object sender, RoutedEventArgs e)
        {
            ConfirmSelection();
        }

        private void ConfirmSelection()
        {
            if (ExeListBox.SelectedItem is ExeOptionItem item)
            {
                SelectedRelativePath = item.RelativePath;
                SelectedName = Path.GetFileNameWithoutExtension(item.Name);
                DialogResult = true;
                Close();
            }
            else
            {
                MessageBox.Show(this, "Por favor selecciona un ejecutable de la lista.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
