using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using NexusTools.Models;
using NexusTools.Services;
using Wpf.Ui.Controls;

namespace NexusTools.Views
{
    public class BatchToolCategoryViewModel : INotifyPropertyChanged
    {
        public ToolItem Tool { get; }
        public string Name => Tool.Name;
        public string Command => Tool.Command;
        public ImageSource? DisplayIcon => Tool.DisplayIcon;
        public List<string> AvailableCategories { get; set; }

        private string _selectedCategory;
        public string SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (_selectedCategory != value)
                {
                    _selectedCategory = value;
                    OnPropertyChanged();
                }
            }
        }

        public BatchToolCategoryViewModel(ToolItem tool, List<string> categories)
        {
            Tool = tool;
            AvailableCategories = categories;
            _selectedCategory = tool.Category;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));
        }
    }

    public partial class BatchCategoryDialog : FluentWindow
    {
        private readonly List<BatchToolCategoryViewModel> _items;

        public BatchCategoryDialog(List<ToolItem> tools)
        {
            InitializeComponent();

            var categories = ConfigService.LoadCategories(tools);
            _items = tools.Select(t => new BatchToolCategoryViewModel(t, categories)).ToList();
            ToolsListControl.ItemsSource = _items;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items)
            {
                string cat = string.IsNullOrWhiteSpace(item.SelectedCategory) ? "General" : item.SelectedCategory.Trim();
                item.Tool.Category = cat;
                ConfigService.AddCategory(cat);
            }

            DialogResult = true;
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
