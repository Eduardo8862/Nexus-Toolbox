using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexusTools.Models;
using NexusTools.Services;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace NexusTools.Views
{
    public partial class AddCategoryDialog : FluentWindow
    {
        public string? CategoryName { get; private set; }
        public string? SelectedIconKey { get; private set; }

        private readonly CategoryInfo? _existingCategory;
        private bool _userManuallySelectedIcon = false;

        public AddCategoryDialog(CategoryInfo? existingCategory = null)
        {
            InitializeComponent();
            _existingCategory = existingCategory;

            BuildIconPicker();

            if (_existingCategory != null)
            {
                Title = "Editar Categoría";
                HeaderTitleText.Text = "Editar Categoría";
                HeaderSubtitleText.Text = $"Modifica el nombre o el icono para '{_existingCategory.Name}'.";
                SubmitButton.Content = "Guardar Cambios";
                CategoryNameTextBox.Text = _existingCategory.Name;
                SuggestionsPanel.Visibility = Visibility.Collapsed;

                string iconKey = _existingCategory.Icon ?? CategoryHelper.GetCategoryIcon(_existingCategory.Name).ToString();
                SelectIcon(iconKey, manual: true);
            }
            else
            {
                // Por defecto seleccionar el icono de etiqueta
                SelectIcon("Tag24", manual: false);
            }

            Loaded += (s, e) =>
            {
                CategoryNameTextBox.Focus();
                if (!string.IsNullOrEmpty(CategoryNameTextBox.Text))
                {
                    CategoryNameTextBox.SelectAll();
                }
            };
        }

        private void BuildIconPicker()
        {
            IconsWrapPanel.Children.Clear();

            foreach (var iconOpt in CategoryHelper.AvailableIcons)
            {
                var btn = new Button
                {
                    Icon = new SymbolIcon(iconOpt.Symbol) { FontSize = 18 },
                    ToolTip = iconOpt.Label,
                    Tag = iconOpt.Key,
                    Width = 38,
                    Height = 38,
                    Padding = new Thickness(0),
                    Margin = new Thickness(3),
                    Appearance = ControlAppearance.Secondary
                };

                btn.Click += (s, e) =>
                {
                    if (s is Button b && b.Tag is string key)
                    {
                        SelectIcon(key, manual: true);
                    }
                };

                IconsWrapPanel.Children.Add(btn);
            }
        }

        private void SelectIcon(string iconKey, bool manual)
        {
            SelectedIconKey = iconKey;
            if (manual)
            {
                _userManuallySelectedIcon = true;
            }

            if (IconsWrapPanel != null)
            {
                foreach (var child in IconsWrapPanel.Children)
                {
                    if (child is Button b && b.Tag is string key)
                    {
                        bool isSelected = string.Equals(key, iconKey, StringComparison.OrdinalIgnoreCase);
                        b.Appearance = isSelected ? ControlAppearance.Primary : ControlAppearance.Secondary;
                    }
                }
            }

            if (HeaderIcon != null && Enum.TryParse<SymbolRegular>(iconKey, true, out var sym))
            {
                HeaderIcon.Symbol = sym;
            }
        }

        private void CategoryNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (CategoryNameTextBox == null || IconsWrapPanel == null) return;

            // Si el usuario no ha escogido un icono a mano, sugerir el icono automáticamente según el texto
            if (!_userManuallySelectedIcon)
            {
                string text = CategoryNameTextBox.Text?.Trim() ?? "";
                var inferred = CategoryHelper.GetCategoryIcon(text);
                SelectIcon(inferred.ToString(), manual: false);
            }
        }

        private void Suggestion_Click(object sender, RoutedEventArgs e)
        {
            if (sender is ContentControl cc && cc.Content is string text)
            {
                CategoryNameTextBox.Text = text;
                _userManuallySelectedIcon = false; // Permitir que auto-seleccione el icono correspondiente
                var inferred = CategoryHelper.GetCategoryIcon(text);
                SelectIcon(inferred.ToString(), manual: true);
                CategoryNameTextBox.Focus();
                CategoryNameTextBox.CaretIndex = CategoryNameTextBox.Text.Length;
            }
        }

        private void CategoryNameTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ConfirmCategory();
            }
            else if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        }

        private void CreateButton_Click(object sender, RoutedEventArgs e)
        {
            ConfirmCategory();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void ConfirmCategory()
        {
            string name = CategoryNameTextBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Por favor escribe un nombre para la categoría.", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                CategoryNameTextBox.Focus();
                return;
            }

            if (name.Equals("Todas", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "'Todas' es un nombre reservado para el filtro global. Por favor elige otro nombre.", "Nombre reservado", MessageBoxButton.OK, MessageBoxImage.Information);
                CategoryNameTextBox.Focus();
                return;
            }

            CategoryName = name;
            DialogResult = true;
            Close();
        }
    }
}
