using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using NexusTools.Models;
using Wpf.Ui.Controls;

namespace NexusTools.Views
{
    public class UpdateCandidateRow : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        public ToolItem Tool { get; init; } = null!;
        public CloudPackageItem Package { get; init; } = null!;
        public string LatestVer { get; init; } = string.Empty;
        public string? DlUrl { get; init; }
        public string? ExpectedSha { get; init; }

        public string Name => Tool.Name;
        public ImageSource? DisplayIcon => Tool.DisplayIcon;
        public string VersionTransitionText => $"v{Tool.LocalVersion ?? "antigua"} ➜ v{LatestVer}";
        public string TypeBadgeText => Package.IsPortable ? "⚡ Portable" : "📦 Instalador USB";

        public Brush TypeBadgeBackground => new SolidColorBrush(
            Package.IsPortable ? Color.FromRgb(6, 78, 59) : Color.FromRgb(30, 41, 59));
        public Brush TypeBadgeBorder => new SolidColorBrush(
            Package.IsPortable ? Color.FromRgb(16, 185, 129) : Color.FromRgb(71, 85, 105));
        public Brush TypeBadgeForeground => new SolidColorBrush(
            Package.IsPortable ? Color.FromRgb(110, 231, 183) : Color.FromRgb(148, 163, 184));

        private bool _isSelected = true;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    if (_isSelected && _ignoreForever)
                    {
                        _ignoreForever = false;
                        OnPropertyChanged(nameof(IgnoreForever));
                    }
                    OnPropertyChanged();
                }
            }
        }

        private bool _ignoreForever;
        public bool IgnoreForever
        {
            get => _ignoreForever;
            set
            {
                if (_ignoreForever != value)
                {
                    _ignoreForever = value;
                    if (_ignoreForever && _isSelected)
                    {
                        _isSelected = false;
                        OnPropertyChanged(nameof(IsSelected));
                    }
                    OnPropertyChanged();
                }
            }
        }
    }

    public partial class UpdatesAvailableDialog : FluentWindow
    {
        private readonly List<UpdateCandidateRow> _rows;

        public List<(ToolItem Tool, CloudPackageItem Package, string LatestVer, string? DlUrl, string? ExpectedSha)> SelectedUpdates { get; private set; } = new();
        public bool AnyIgnoreChanged { get; private set; }

        public UpdatesAvailableDialog(List<(ToolItem Tool, CloudPackageItem Package, string LatestVer, string? DlUrl, string? ExpectedSha)> updates)
        {
            InitializeComponent();

            _rows = updates.Select(u => new UpdateCandidateRow
            {
                Tool = u.Tool,
                Package = u.Package,
                LatestVer = u.LatestVer,
                DlUrl = u.DlUrl,
                ExpectedSha = u.ExpectedSha,
                IsSelected = true,
                IgnoreForever = false
            }).ToList();

            UpdatesItemsControl.ItemsSource = _rows;

            HeaderTitleText.Text = updates.Count == 1
                ? "¡Se encontró 1 actualización disponible en la nube!"
                : $"¡Se encontraron {updates.Count} actualizaciones disponibles en la nube!";

            int portableCount = updates.Count(u => u.Package.IsPortable);
            int installerCount = updates.Count(u => !u.Package.IsPortable);

            if (portableCount > 0 && installerCount > 0)
            {
                SummaryInfoText.Text = $"Incluye {portableCount} aplicación(es) portable(s) y {installerCount} instalador(es) para tu USB. Las herramientas portables se actualizarán en su carpeta y los instaladores reemplazarán la versión previa.";
            }
            else if (installerCount > 0)
            {
                SummaryInfoText.Text = "Las actualizaciones corresponden a instaladores para tu USB. Se descargará el instalador más reciente sustituyendo el archivo anterior.";
            }
            else
            {
                SummaryInfoText.Text = "Las herramientas portables seleccionadas se actualizarán de forma segura en tu carpeta PortableApps.";
            }

            UpdateSelectionSummary();
        }

        private void UpdateSelectionSummary()
        {
            int selected = _rows.Count(r => r.IsSelected && !r.IgnoreForever);
            int ignored = _rows.Count(r => r.IgnoreForever);

            if (ignored > 0)
            {
                SelectedCountText.Text = $"{selected} para actualizar · {ignored} excluida(s)";
            }
            else
            {
                SelectedCountText.Text = $"{selected} de {_rows.Count} seleccionada(s) para actualizar";
            }

            ConfirmUpdateBtn.IsEnabled = selected > 0 || ignored > 0;
            ConfirmUpdateBtn.Content = selected > 0
                ? $"Actualizar ({selected})"
                : "Guardar Exclusiones";
        }

        private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectionSummary();
        }

        private void IgnoreForeverCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSelectionSummary();
        }

        private void ToggleSelectAllBtn_Click(object sender, RoutedEventArgs e)
        {
            bool allSelected = _rows.All(r => r.IsSelected);
            foreach (var row in _rows)
            {
                row.IsSelected = !allSelected;
            }
            UpdateSelectionSummary();
        }

        private void ApplyIgnoredFlags()
        {
            foreach (var row in _rows.Where(r => r.IgnoreForever))
            {
                row.Tool.IgnoreUpdates = true;
                AnyIgnoreChanged = true;
            }
        }

        private void ConfirmUpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            ApplyIgnoredFlags();

            SelectedUpdates = _rows
                .Where(r => r.IsSelected && !r.IgnoreForever)
                .Select(r => (r.Tool, r.Package, r.LatestVer, r.DlUrl, r.ExpectedSha))
                .ToList();

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            ApplyIgnoredFlags();
            DialogResult = false;
            Close();
        }
    }
}

