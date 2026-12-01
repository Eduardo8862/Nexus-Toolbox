using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexusTools.Models;
using NexusTools.Services;
using NexusTools.Views;
using Wpf.Ui.Controls;
using MessageBox = NexusTools.Views.FluentMessageDialog;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MessageBoxImage = System.Windows.MessageBoxImage;
using Path = System.IO.Path;
using File = System.IO.File;
using Directory = System.IO.Directory;

namespace NexusTools
{
    public partial class MainWindow : FluentWindow
    {
        private List<ToolItem> _allTools = new();
        private readonly RangeObservableCollection<ToolItem> _filteredTools = new();
        private string _selectedCategory = "Todas";
        private string _searchFilter = "";
        private List<ToolItem> _lastIndexedTools = new();
        private bool _isScanning = false;

        // --- CAMPOS PARA DESCARGAS EN LA NUBE ---
        private List<CloudPackageItem> _allCloudPackages = new();
        private readonly RangeObservableCollection<CloudPackageItem> _filteredCloudPackages = new();
        private readonly RangeObservableCollection<ToolItem> _activeUpdateTools = new();
        private ToolItem? _currentContextTool;
        private CloudPackageItem? _currentContextCloudPkg;
        private bool _isUpdatingLocalTools = false;
        private string _selectedCloudCategory = "Todas";
        private string _searchCloudFilter = "";
        private bool _isCloudInitialized = false;
        private bool _isCloudBusy = false;
        private CancellationTokenSource? _cloudCts;
        private Task? _cloudPreloadTask;

        public MainWindow()
        {
            InitializeComponent();
            ToolsItemsControl.ItemsSource = _filteredTools;
            CloudItemsControl.ItemsSource = _filteredCloudPackages;
            UpdateProgressItemsControl.ItemsSource = _activeUpdateTools;

            Loaded += MainWindow_Loaded;
            ContentRendered += MainWindow_ContentRendered;
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            LoadTools();
            UpdateThemeButtonUI(Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme());

            // Carga de iconos y auto-indexación en segundo plano sin congelar la interfaz
            _ = LoadIconsAndAutoIndexAsync();

            // Pre-cargar datos y logos del catálogo en segundo plano en memoria RAM (sin instanciar controles visuales ocultos)
            _cloudPreloadTask = PreloadCloudCatalogAsync();
        }

        private void MainWindow_ContentRendered(object? sender, EventArgs e)
        {
            // Pre-calentar el Popup nativo Win32 y los glifos de SymbolIcon del ContextMenu de forma invisible
            // para que el primer clic derecho del usuario abra en 0 ms reales.
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (TryFindResource("ToolCardContextMenu") is ContextMenu cm)
                    {
                        cm.Opacity = 0;
                        cm.MaxWidth = 1;
                        cm.MaxHeight = 1;
                        cm.PlacementTarget = this;
                        cm.IsOpen = true;
                        cm.UpdateLayout();
                        cm.IsOpen = false;
                        cm.ClearValue(FrameworkElement.MaxWidthProperty);
                        cm.ClearValue(FrameworkElement.MaxHeightProperty);
                        cm.Opacity = 1;
                    }
                }
                catch { }
            }, System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var source = System.Windows.Interop.HwndSource.FromHwnd(handle);
            source?.AddHook(WndProc);
            SingleInstanceHelper.AllowMessageThroughFilter();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == (int)SingleInstanceHelper.WM_SHOWME)
            {
                BringToFront();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void BringToFront()
        {
            Dispatcher.Invoke(() =>
            {
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }

                var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                SingleInstanceHelper.ShowWindow(handle, SingleInstanceHelper.SW_RESTORE);
                SingleInstanceHelper.SetForegroundWindow(handle);

                Show();
                Activate();
                Topmost = true;
                Topmost = false;
                Focus();
            });
        }

        private async Task LoadIconsAndAutoIndexAsync()
        {
            var toolsSnapshot = _allTools.ToList();
            await Task.Run(() =>
            {
                // Pasada 1 (Prioritaria): Cargar todos los iconos primero sin esperar por FileVersionInfo
                foreach (var tool in toolsSnapshot)
                {
                    if (tool.DisplayIcon == null)
                    {
                        var icon = IconHelper.GetIcon(tool.Command, tool.Icon);
                        if (icon != null)
                        {
                            Dispatcher.InvokeAsync(() =>
                            {
                                tool.DisplayIcon = icon;
                            });
                        }
                    }
                }

                // Pasada 2 (Baja prioridad): Detectar versiones de archivos locales en segundo plano
                foreach (var tool in toolsSnapshot)
                {
                    if (tool.LocalVersion == null && !tool.IsIso && !tool.IsWebCommand)
                    {
                        var ver = VersionService.DetectLocalVersion(tool);
                        if (ver != null)
                        {
                            Dispatcher.InvokeAsync(() =>
                            {
                                tool.LocalVersion = ver;
                            }, System.Windows.Threading.DispatcherPriority.Background);
                        }
                    }
                }
            });

            await CheckAndAutoIndexToolsAsync(isManualScan: false);
        }

        private void LoadTools()
        {
            var rawTools = ConfigService.LoadConfig();
            var (cleanedTools, configUpdated) = ToolCatalogSanitizerService.SanitizeAndReconcile(rawTools);
            _allTools = cleanedTools;

            // Evaluar en paralelo (<3 ms) la existencia de archivos .txt de licencias y carpetas complementarias
            // para que los badges e ítems del menú contextual estén listos desde el primer fotograma
            Parallel.ForEach(_allTools, tool =>
            {
                tool.FileExists = tool.CheckFileExistsOnDisk();
                tool.RefreshCompanionStatus();
            });

            if (configUpdated)
            {
                ConfigService.SaveConfig(_allTools);
            }

            RebuildCategoryButtons();
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            _filteredTools.Clear();

            var query = _allTools.AsEnumerable();

            // Filtrar por categoría
            if (!_selectedCategory.Equals("Todas", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(t => t.Category.Equals(_selectedCategory, StringComparison.OrdinalIgnoreCase));
            }

            // Filtrar por texto de búsqueda
            if (!string.IsNullOrWhiteSpace(_searchFilter))
            {
                query = query.Where(t =>
                    t.Name.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase) ||
                    t.Command.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase) ||
                    (t.Description != null && t.Description.Contains(_searchFilter, StringComparison.OrdinalIgnoreCase)));
            }

            _filteredTools.ReplaceRange(query);

            if (EmptyStatePanel != null)
            {
                EmptyStatePanel.Visibility = (_allTools.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            }

            if (NoSearchResultsPanel != null)
            {
                NoSearchResultsPanel.Visibility = (_allTools.Count > 0 && _filteredTools.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            }

            StatusText.Text = $"Modo Portable | {_allTools.Count} herramientas ({_filteredTools.Count} visibles)";
        }

        private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchFilter = SearchTextBox.Text?.Trim() ?? "";
            ApplyFilter();
        }

        private void RebuildCategoryButtons()
        {
            CategoriesPanel.Children.Clear();

            // 1. Botón "Todas"
            var allBtn = new Wpf.Ui.Controls.Button
            {
                Content = "Todas",
                Icon = new SymbolIcon(SymbolRegular.Apps24) { FontSize = 14 },
                Appearance = _selectedCategory == "Todas" ? ControlAppearance.Primary : ControlAppearance.Secondary,
                Tag = "Todas",
                Height = 32,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(12, 0, 12, 0),
                ToolTip = $"Todas las herramientas ({_allTools.Count})"
            };
            allBtn.Click += CategoryBtn_Click;
            CategoriesPanel.Children.Add(allBtn);

            // 2. Categorías dinámicas (con sus iconos personalizados o sugeridos)
            var categoryInfos = ConfigService.LoadCategoryInfos(_allTools);
            foreach (var catInfo in categoryInfos)
            {
                string catName = catInfo.Name;
                var iconSymbol = CategoryHelper.GetCategoryIcon(catName, catInfo.Icon);
                int count = _allTools.Count(t => string.Equals(t.Category, catName, StringComparison.OrdinalIgnoreCase));

                var btn = new Wpf.Ui.Controls.Button
                {
                    Content = catName,
                    Icon = new SymbolIcon(iconSymbol) { FontSize = 14 },
                    Appearance = string.Equals(_selectedCategory, catName, StringComparison.OrdinalIgnoreCase)
                        ? ControlAppearance.Primary
                        : ControlAppearance.Secondary,
                    Tag = catName,
                    Height = 32,
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(11, 0, 11, 0),
                    ToolTip = $"{catName} ({count} herramienta(s))"
                };
                btn.Click += CategoryBtn_Click;

                // Menú contextual para EDITAR y ELIMINAR categorías
                var cm = new System.Windows.Controls.ContextMenu();

                var editItem = new System.Windows.Controls.MenuItem
                {
                    Header = $"Editar categoría '{catName}'",
                    Icon = new SymbolIcon(SymbolRegular.Edit24)
                };
                var catInfoCopy = catInfo;
                editItem.Click += (s, e) => EditCategory(catInfoCopy);
                cm.Items.Add(editItem);

                // Si no es una de las categorías por defecto del sistema, permitir eliminarla
                if (!CategoryHelper.IsDefaultCategory(catName))
                {
                    var delItem = new System.Windows.Controls.MenuItem
                    {
                        Header = $"Eliminar categoría '{catName}'",
                        Icon = new SymbolIcon(SymbolRegular.Delete24)
                    };
                    string catCopy = catName;
                    delItem.Click += (s, e) => DeleteCategory(catCopy);
                    cm.Items.Add(delItem);
                }

                btn.ContextMenu = cm;
                CategoriesPanel.Children.Add(btn);
            }

            Dispatcher.InvokeAsync(UpdateCategoriesScrollButtons, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CategoriesScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
            {
                sv.ScrollToHorizontalOffset(Math.Clamp(sv.HorizontalOffset - (e.Delta * 0.75), 0, sv.ScrollableWidth));
                e.Handled = true;
            }
        }

        private void CategoriesScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateCategoriesScrollButtons();
        }

        private void UpdateCategoriesScrollButtons()
        {
            if (CategoriesScrollViewer == null || CatScrollLeftBtn == null || CatScrollRightBtn == null) return;

            if (CategoriesScrollViewer.ScrollableWidth > 0.5)
            {
                CatScrollLeftBtn.Visibility = CategoriesScrollViewer.HorizontalOffset > 2 ? Visibility.Visible : Visibility.Collapsed;
                CatScrollRightBtn.Visibility = CategoriesScrollViewer.HorizontalOffset < CategoriesScrollViewer.ScrollableWidth - 2 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                CatScrollLeftBtn.Visibility = Visibility.Collapsed;
                CatScrollRightBtn.Visibility = Visibility.Collapsed;
            }
        }

        private void CatScrollLeftBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CategoriesScrollViewer != null)
            {
                CategoriesScrollViewer.ScrollToHorizontalOffset(Math.Max(0, CategoriesScrollViewer.HorizontalOffset - 200));
            }
        }

        private void CatScrollRightBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CategoriesScrollViewer != null)
            {
                CategoriesScrollViewer.ScrollToHorizontalOffset(Math.Min(CategoriesScrollViewer.ScrollableWidth, CategoriesScrollViewer.HorizontalOffset + 200));
            }
        }

        private void AddCategoryBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dlg = new AddCategoryDialog { Owner = this };
                if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.CategoryName))
                {
                    string newCat = dlg.CategoryName.Trim();
                    string? iconKey = dlg.SelectedIconKey;
                    ConfigService.AddOrUpdateCategory(newCat, iconKey);
                    _selectedCategory = newCat;
                    RebuildCategoryButtons();
                    ApplyFilter();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al abrir el creador de categorías:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void EditCategory(CategoryInfo catInfo)
        {
            try
            {
                var dlg = new AddCategoryDialog(catInfo) { Owner = this };
                if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.CategoryName))
                {
                    string newName = dlg.CategoryName.Trim();
                    string? newIcon = dlg.SelectedIconKey;

                    ConfigService.RenameCategory(catInfo.Name, newName, newIcon, _allTools);

                    if (string.Equals(_selectedCategory, catInfo.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        _selectedCategory = newName;
                    }

                    RebuildCategoryButtons();
                    ApplyFilter();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al editar la categoría:\n{ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DeleteCategory(string category)
        {
            var toolsInCat = _allTools.Where(t => string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
            if (toolsInCat.Count > 0)
            {
                var res = MessageBox.Show(
                    this,
                    $"Hay {toolsInCat.Count} herramienta(s) asignadas a la categoría '{category}'.\n\n¿Deseas moverlas a 'General' y eliminar esta categoría?",
                    "Eliminar Categoría",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res != MessageBoxResult.Yes) return;

                foreach (var tool in toolsInCat)
                {
                    tool.Category = "General";
                }
                ConfigService.SaveConfig(_allTools);
            }
            else
            {
                var res = MessageBox.Show(
                    this,
                    $"¿Estás seguro de que deseas eliminar la categoría '{category}'?",
                    "Eliminar Categoría",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res != MessageBoxResult.Yes) return;
            }

            ConfigService.RemoveCategory(category);
            if (string.Equals(_selectedCategory, category, StringComparison.OrdinalIgnoreCase))
            {
                _selectedCategory = "Todas";
            }
            RebuildCategoryButtons();
            ApplyFilter();
        }

        private void CategoryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string cat)
            {
                _selectedCategory = cat;
                btn.BringIntoView();

                // Actualizar estado visual de los botones de categoría
                foreach (var child in CategoriesPanel.Children)
                {
                    if (child is Wpf.Ui.Controls.Button cBtn && cBtn.Tag is string cTag)
                    {
                        if (cTag == "+add")
                        {
                            cBtn.Appearance = ControlAppearance.Transparent;
                        }
                        else
                        {
                            cBtn.Appearance = string.Equals(cTag, _selectedCategory, StringComparison.OrdinalIgnoreCase)
                                ? ControlAppearance.Primary
                                : ControlAppearance.Secondary;
                        }
                    }
                }

                ApplyFilter();
            }
        }

        private void ToolCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ToolItem tool)
            {
                RunTool(tool);
            }
        }

        private async void RunTool(ToolItem tool, bool force32 = false, bool force64 = false, bool asAdmin = false)
        {
            tool.RefreshFileExists();

            if (tool.IsMissing)
            {
                var result = MessageBox.Show(
                    this,
                    $"El archivo ejecutable de '{tool.Name}' no se encuentra en la ruta esperada:\n\n" +
                    $"• {tool.Command}\n\n" +
                    $"Es posible que haya sido eliminado de PortableApps o que esté en otra ubicación.\n\n" +
                    $"¿Qué deseas hacer?\n\n" +
                    $"• Sí: 🔍 Buscar y reubicar el archivo\n" +
                    $"• No: 🗑️ Eliminar '{tool.Name}' de NexusToolbox\n" +
                    $"• Cancelar: No hacer nada",
                    "Herramienta no encontrada",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);

                if (result == MessageBoxResult.Yes)
                {
                    var ofd = new Microsoft.Win32.OpenFileDialog
                    {
                        Title = $"Reubicar archivo para '{tool.Name}'",
                        Filter = "Todos los compatibles (*.exe;*.ps1;*.bat;*.cmd;*.iso;*.img)|*.exe;*.ps1;*.bat;*.cmd;*.iso;*.img|Archivos Ejecutables y Scripts (*.exe;*.ps1;*.bat;*.cmd)|*.exe;*.ps1;*.bat;*.cmd|Imágenes de Disco (*.iso;*.img)|*.iso;*.img|Todos los archivos (*.*)|*.*"
                    };

                    if (ofd.ShowDialog(this) == true)
                    {
                        string newPath = ofd.FileName;
                        tool.Command = PortableManager.IsInsideBase(newPath)
                            ? PortableManager.GetRelativePath(newPath)
                            : newPath;

                        tool.RefreshFileExists();
                        tool.DisplayIcon = IconHelper.GetIcon(tool.Command, tool.Icon);
                        ConfigService.SaveConfig(_allTools);
                        ApplyFilter();
                    }
                }
                else if (result == MessageBoxResult.No)
                {
                    _allTools.Remove(tool);
                    ConfigService.SaveConfig(_allTools);
                    ApplyFilter();
                }
                return;
            }

            // Confirmación de seguridad para scripts locales (.ps1, .bat, .cmd) y comandos web/remotos
            bool bypassExecutionPolicy = true;
            if (tool.RequiresSecurityConfirmation)
            {
                string scriptType = tool.IsWebCommand
                    ? "un comando en línea desde la red (One-Liner)"
                    : tool.IsPowerShellScript
                        ? "un script local de PowerShell"
                        : "un script por lotes de Windows (.bat / .cmd)";

                string elevationNotice = asAdmin
                    ? "⚠️ ELEVADO (Ejecutar como Administrador)"
                    : "Usuario estándar (Sin elevación)";

                bool isPowerShell = tool.IsWebCommand || tool.IsPowerShellScript;
                var (confirmed, useBypass) = FluentMessageDialog.ShowSecurityConfirmation(
                    this,
                    tool.Name,
                    scriptType,
                    tool.Command,
                    elevationNotice,
                    isPowerShell);

                if (!confirmed)
                    return;

                bypassExecutionPolicy = useBypass;
            }

            try
            {
                if (tool.IsIso)
                {
                    StatusText.Text = asAdmin 
                        ? $"Montando e instalando (Elevado): {tool.Name}..." 
                        : $"Montando e instalando: {tool.Name}...";

                    string baseDir = PortableManager.BaseDirectory;
                    string fullPath = Path.IsPathRooted(tool.Command) ? tool.Command : Path.Combine(baseDir, tool.Command);
                    var (ok, isoMsg) = await ProcessRunner.RunIsoAsync(fullPath, openExplorerOnly: false, asAdmin: asAdmin);
                    StatusText.Text = isoMsg;
                    if (!ok)
                    {
                        MessageBox.Show(this, isoMsg, "Aviso al montar imagen", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    return;
                }

                ProcessRunner.Run(tool, force32: force32, force64: force64, asAdmin: asAdmin, bypassExecutionPolicy: bypassExecutionPolicy);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Error al ejecutar '{tool.Name}':\n{ex.Message}", "Error al ejecutar", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private ToolItem? GetContextTool(object sender)
        {
            if (sender is FrameworkElement fe)
            {
                if (fe.DataContext is ToolItem direct) return direct;
                if (fe.Parent is ContextMenu cm && (cm.PlacementTarget as FrameworkElement)?.DataContext is ToolItem targetTool)
                    return targetTool;
            }
            return _currentContextTool;
        }

        private void ToolCard_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ToolItem tool)
            {
                _currentContextTool = tool;
                if (TryFindResource("ToolCardContextMenu") is ContextMenu cm)
                {
                    ConfigureToolContextMenu(cm, tool);
                }
            }
        }

        private void ToolCard_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is ToolItem tool)
            {
                _currentContextTool = tool;
                if (TryFindResource("ToolCardContextMenu") is ContextMenu cm)
                {
                    ConfigureToolContextMenu(cm, tool);
                }
            }
        }

        private void ToolCardContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is ContextMenu cm)
            {
                var tool = (cm.PlacementTarget as FrameworkElement)?.DataContext as ToolItem ?? _currentContextTool;
                if (tool != null)
                {
                    _currentContextTool = tool;
                    ConfigureToolContextMenu(cm, tool);
                }
            }
        }

        private static void ConfigureToolContextMenu(ContextMenu cm, ToolItem tool)
        {
            foreach (var obj in cm.Items)
            {
                if (obj is not System.Windows.Controls.MenuItem mi || mi.Tag is not string tag)
                    continue;

                switch (tag)
                {
                    case "Run":
                        mi.Header = tool.IsIso ? "Montar e Instalar" : "Ejecutar";
                        break;
                    case "Run64":
                    case "Run32":
                        mi.Visibility = tool.IsDualArchitecture ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "MountExplorer":
                    case "DismountIso":
                        mi.Visibility = tool.IsIso ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "UpdateTool":
                        mi.Visibility = tool.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
                        break;
                    case "ToggleIgnoreUpdates":
                        mi.Visibility = (tool.IsIso || tool.IsWebCommand) ? Visibility.Collapsed : Visibility.Visible;
                        mi.Header = tool.IgnoreUpdates
                            ? "Incluir nuevamente en actualizaciones"
                            : "Excluir de la búsqueda de actualizaciones";
                        break;
                    case "CompanionTxt":
                        mi.Visibility = Visibility.Visible;
                        mi.Header = tool.HasCompanionTxt
                            ? "Ver / Editar licencias o notas (.txt)"
                            : "Crear / Asociar notas o licencias (.txt)";
                        mi.FontWeight = tool.HasCompanionTxt ? FontWeights.SemiBold : FontWeights.Normal;
                        break;
                    case "CompanionFolder":
                        mi.Visibility = Visibility.Visible;
                        mi.Header = tool.HasCompanionFolder
                            ? "Abrir carpeta de archivos complementarios"
                            : "Asociar carpeta de archivos extra...";
                        mi.FontWeight = tool.HasCompanionFolder ? FontWeights.SemiBold : FontWeights.Normal;
                        break;
                    case "OpenLocation":
                        mi.Visibility = tool.IsWebCommand ? Visibility.Collapsed : Visibility.Visible;
                        break;
                }
            }
        }

        private void ContextRun_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                RunTool(tool, asAdmin: false);
            }
        }

        private void ContextRunAdmin_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                RunTool(tool, asAdmin: true);
            }
        }

        private void ContextRun64_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                RunTool(tool, force64: true);
            }
        }

        private void ContextRun32_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                RunTool(tool, force32: true);
            }
        }

        private async void ContextMountExplorer_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                try
                {
                    string baseDir = PortableManager.BaseDirectory;
                    string fullPath = Path.IsPathRooted(tool.Command) ? tool.Command : Path.Combine(baseDir, tool.Command);
                    StatusText.Text = $"Montando ISO en el Explorador: {tool.Name}...";
                    var (ok, isoMsg) = await ProcessRunner.RunIsoAsync(fullPath, openExplorerOnly: true);
                    StatusText.Text = isoMsg;
                    if (!ok)
                    {
                        MessageBox.Show(this, isoMsg, "Error al montar ISO", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Error al montar la ISO '{tool.Name}':\n{ex.Message}", "Error al montar ISO", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ContextDismountIso_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                try
                {
                    string baseDir = PortableManager.BaseDirectory;
                    string fullPath = Path.IsPathRooted(tool.Command) ? tool.Command : Path.Combine(baseDir, tool.Command);
                    ProcessRunner.DismountIso(fullPath);
                    StatusText.Text = $"ISO desmontada: {tool.Name}";
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Error al desmontar la ISO '{tool.Name}':\n{ex.Message}", "Error al desmontar ISO", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void ContextEdit_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                var dialog = new AddEditToolDialog(tool) { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    tool.Name = dialog.ResultItem.Name;
                    tool.Command = dialog.ResultItem.Command;
                    tool.Command32 = dialog.ResultItem.Command32;
                    tool.Architecture = dialog.ResultItem.Architecture;
                    tool.Category = dialog.ResultItem.Category;
                    tool.Description = dialog.ResultItem.Description;
                    tool.CompanionTxtPath = dialog.ResultItem.CompanionTxtPath;
                    tool.CompanionFolderPath = dialog.ResultItem.CompanionFolderPath;
                    tool.IgnoreUpdates = dialog.ResultItem.IgnoreUpdates;
                    ConfigService.OrganizeToolsIntoCategoryFolders(_allTools);
                    tool.FileExists = tool.CheckFileExistsOnDisk();
                    tool.RefreshCompanionStatus();
                    tool.DisplayIcon = IconHelper.GetIcon(tool.Command, tool.Icon);

                    ConfigService.SaveConfig(_allTools);
                    RebuildCategoryButtons();
                    ApplyFilter();
                }
            }
        }

        private void ContextEditCompanionTxt_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                OpenCompanionTxtEditor(tool);
            }
        }

        private void CompanionTxtBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (GetContextTool(sender) is ToolItem tool)
            {
                OpenCompanionTxtEditor(tool);
            }
        }

        private void OpenCompanionTxtEditor(ToolItem tool)
        {
            var editor = new CompanionTextEditorDialog(tool) { Owner = this };
            editor.ShowDialog();
            if (editor.SavedChanges)
            {
                tool.RefreshCompanionStatus();
                ConfigService.SaveConfig(_allTools);
                StatusText.Text = $"✓ Licencias / notas de '{tool.Name}' actualizadas";
            }
        }

        private void ContextOpenCompanionFolder_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                OpenOrAssignCompanionFolder(tool);
            }
        }

        private void CompanionFolderBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (GetContextTool(sender) is ToolItem tool)
            {
                OpenOrAssignCompanionFolder(tool);
            }
        }

        private void OpenOrAssignCompanionFolder(ToolItem tool)
        {
            string? folder = CompanionService.GetCompanionFolder(tool);
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
            {
                Process.Start("explorer.exe", $"\"{folder}\"");
                StatusText.Text = $"📂 Carpeta complementaria abierta: {new System.IO.DirectoryInfo(folder).Name}";
                return;
            }

            var fd = new Microsoft.Win32.OpenFolderDialog
            {
                Title = $"Seleccionar carpeta de archivos complementarios para '{tool.Name}'",
                InitialDirectory = PortableManager.PortableDirectory
            };

            if (fd.ShowDialog(this) == true)
            {
                tool.CompanionFolderPath = PortableManager.IsInsideBase(fd.FolderName)
                    ? PortableManager.GetRelativePath(fd.FolderName)
                    : fd.FolderName;
                tool.RefreshCompanionStatus();
                ConfigService.SaveConfig(_allTools);
                Process.Start("explorer.exe", $"\"{fd.FolderName}\"");
            }
        }

        private void ContextToggleIgnoreUpdates_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                tool.IgnoreUpdates = !tool.IgnoreUpdates;
                ConfigService.SaveConfig(_allTools);

                StatusText.Text = tool.IgnoreUpdates
                    ? $"🔇 '{tool.Name}' fue excluido de la búsqueda de actualizaciones"
                    : $"🔔 '{tool.Name}' fue incluido nuevamente en la búsqueda de actualizaciones";
            }
        }

        private void UpdateBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (GetContextTool(sender) is ToolItem tool)
            {
                if (tool.IsUpdating)
                {
                    UpdateDetailsPanel.Visibility = Visibility.Visible;
                }
                else if (tool.HasUpdate)
                {
                    ContextUpdateTool_Click(sender, e);
                }
            }
        }

        private void LocalStatusPanel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_activeUpdateTools.Count > 0)
            {
                UpdateDetailsPanel.Visibility = UpdateDetailsPanel.Visibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                return;
            }

            var pendingUpdates = _allTools.Where(t => t.HasUpdate && !t.IgnoreUpdates).ToList();
            if (pendingUpdates.Count > 0)
            {
                _activeUpdateTools.ReplaceRange(pendingUpdates);
                foreach (var t in pendingUpdates)
                {
                    t.UpdateProgress = 0;
                    t.UpdateStatusText = $"Actualización disponible: v{t.LocalVersion ?? "antigua"} ➜ v{t.LatestVersion}";
                }
                UpdateDetailsHeaderText.Text = $"{pendingUpdates.Count} actualización(es) disponible(s)";
                UpdateDetailsPanel.Visibility = UpdateDetailsPanel.Visibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
        }

        private void CloseUpdateDetailsBtn_Click(object sender, RoutedEventArgs e)
        {
            UpdateDetailsPanel.Visibility = Visibility.Collapsed;
        }

        private void ContextOpenLocation_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                ProcessRunner.OpenFileLocation(tool.Command);
            }
        }

        private void ContextCopyCommand_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                Clipboard.SetText(tool.Command);
            }
        }

        private void ContextDelete_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextTool(sender) is ToolItem tool)
            {
                var confirm = MessageBox.Show(
                    this,
                    $"¿Estás seguro de que deseas eliminar '{tool.Name}' de NexusToolbox?",
                    "Eliminar Herramienta",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm == MessageBoxResult.Yes)
                {
                    _allTools.Remove(tool);
                    ConfigService.SaveConfig(_allTools);
                    RebuildCategoryButtons();
                    ApplyFilter();
                }
            }
        }

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            string? initialCategory = (_selectedCategory != null && !_selectedCategory.Equals("Todas", StringComparison.OrdinalIgnoreCase))
                ? _selectedCategory
                : null;

            var dialog = new AddEditToolDialog(null, initialCategory) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                var newTool = dialog.ResultItem;
                _allTools.Add(newTool);
                ConfigService.OrganizeToolsIntoCategoryFolders(_allTools);
                newTool.FileExists = newTool.CheckFileExistsOnDisk();
                newTool.RefreshCompanionStatus();
                newTool.DisplayIcon = IconHelper.GetIcon(newTool.Command, newTool.Icon);

                ConfigService.SaveConfig(_allTools);
                RebuildCategoryButtons();
                ApplyFilter();
            }
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                PortableManager.EnsurePortableDirectory();
                Process.Start("explorer.exe", ConfigService.PortableAppsDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"No se pudo abrir la carpeta PortableApps: {ex.Message}", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ThemeToggleBtn_Click(object sender, RoutedEventArgs e)
        {
            ThemeService.ToggleTheme(Resources, ThemeToggleBtn);
        }

        private void UpdateThemeButtonUI(Wpf.Ui.Appearance.ApplicationTheme theme)
        {
            ThemeService.ApplyBadgePalette(Resources, theme, ThemeToggleBtn);
        }

        private async Task CheckAndAutoIndexToolsAsync(bool isManualScan = false)
        {
            if (_isScanning)
            {
                if (isManualScan)
                {
                    MessageBox.Show(
                        this,
                        "Ya se está ejecutando un escaneo de herramientas en segundo plano. Por favor espera a que finalice.",
                        "Escaneo en Progreso",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                return;
            }

            _isScanning = true;
            if (ScanPortableBtn != null) ScanPortableBtn.IsEnabled = false;
            if (EmptyScanPortableBtn != null) EmptyScanPortableBtn.IsEnabled = false;

            try
            {
                if (isManualScan)
                {
                    StatusText.Text = "Escaneando PortableApps en segundo plano...";
                }

                var currentTools = _allTools.ToList();
                var unindexed = await Task.Run(() => PortableScanner.ScanUnindexedTools(currentTools));

                if (unindexed.Count > 0)
                {
                    foreach (var tool in unindexed)
                    {
                        _allTools.Add(tool);
                        ConfigService.AddCategory(tool.Category);
                    }

                    ConfigService.OrganizeToolsIntoCategoryFolders(_allTools);
                    foreach (var tool in unindexed)
                    {
                        tool.FileExists = tool.CheckFileExistsOnDisk();
                        tool.RefreshCompanionStatus();
                    }
                    ConfigService.SaveConfig(_allTools);
                    _lastIndexedTools = new List<ToolItem>(unindexed);

                    string sampleNames = string.Join(", ", unindexed.Take(3).Select(t => t.Name));
                    if (unindexed.Count > 3) sampleNames += "...";

                    AutoIndexBannerText.Text = $"Se indexaron {unindexed.Count} herramienta(s) nueva(s) ({sampleNames}) con categoría sugerida.";
                    AutoIndexBanner.Visibility = Visibility.Visible;

                    RebuildCategoryButtons();
                    ApplyFilter();

                    // Cargar los iconos de las herramientas indexadas en segundo plano
                    _ = Task.Run(() =>
                    {
                        foreach (var tool in unindexed)
                        {
                            var icon = IconHelper.GetIcon(tool.Command, tool.Icon);
                            if (icon != null)
                            {
                                Dispatcher.InvokeAsync(() => { tool.DisplayIcon = icon; });
                            }
                        }
                    });
                }
                else if (isManualScan)
                {
                    if (ConfigService.OrganizeToolsIntoCategoryFolders(_allTools))
                    {
                        ApplyFilter();
                    }
                    StatusText.Text = $"Modo Portable | {_allTools.Count} herramientas ({_filteredTools.Count} visibles)";
                    MessageBox.Show(
                        this,
                        "La carpeta PortableApps está sincronizada. No se encontraron herramientas nuevas o sin indexar.",
                        "Escaneo Completado",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            finally
            {
                _isScanning = false;
                if (ScanPortableBtn != null) ScanPortableBtn.IsEnabled = true;
                if (EmptyScanPortableBtn != null) EmptyScanPortableBtn.IsEnabled = true;
            }
        }

        private void ReviewCategoriesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_lastIndexedTools.Count > 0)
            {
                var dialog = new BatchCategoryDialog(_lastIndexedTools) { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    ConfigService.OrganizeToolsIntoCategoryFolders(_allTools);
                    ConfigService.SaveConfig(_allTools);
                    RebuildCategoryButtons();
                    ApplyFilter();
                    AutoIndexBanner.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void DismissBannerBtn_Click(object sender, RoutedEventArgs e)
        {
            AutoIndexBanner.Visibility = Visibility.Collapsed;
        }

        private async void ScanPortableBtn_Click(object sender, RoutedEventArgs e)
        {
            await CheckAndAutoIndexToolsAsync(isManualScan: true);
        }

        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseDown(e);

            if (UpdateDetailsPanel != null && UpdateDetailsPanel.Visibility == Visibility.Visible)
            {
                if (e.OriginalSource is DependencyObject source)
                {
                    if (IsDescendantOf(source, UpdateDetailsPanel) || IsDescendantOf(source, LocalStatusPanel))
                    {
                        return;
                    }
                }

                UpdateDetailsPanel.Visibility = Visibility.Collapsed;
                e.Handled = true;
            }
        }

        private static bool IsDescendantOf(DependencyObject? current, DependencyObject target)
        {
            while (current != null)
            {
                if (ReferenceEquals(current, target))
                    return true;

                if (current is System.Windows.Media.Visual || current is System.Windows.Media.Media3D.Visual3D)
                {
                    current = System.Windows.Media.VisualTreeHelper.GetParent(current);
                }
                else
                {
                    current = LogicalTreeHelper.GetParent(current);
                }
            }
            return false;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape && UpdateDetailsPanel != null && UpdateDetailsPanel.Visibility == Visibility.Visible)
            {
                UpdateDetailsPanel.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (LocalViewContainer.Visibility == Visibility.Visible)
                {
                    SearchTextBox.Focus();
                    SearchTextBox.SelectAll();
                }
                else
                {
                    CloudSearchTextBox.Focus();
                    CloudSearchTextBox.SelectAll();
                }
                e.Handled = true;
            }
        }

        // ========================================================
        // --- NAVEGACIÓN ENTRE VISTA LOCAL Y DESCARGAS EN NUBE ---
        // ========================================================

        private void TabLocalBtn_Click(object sender, RoutedEventArgs e)
        {
            CloudViewContainer.Visibility = Visibility.Collapsed;
            CloudViewContainer.IsHitTestVisible = false;
            LocalViewContainer.Visibility = Visibility.Visible;
            LocalViewContainer.IsHitTestVisible = true;
            TabLocalBtn.Appearance = ControlAppearance.Primary;
            TabCloudBtn.Appearance = ControlAppearance.Secondary;
        }

        private async void TabCloudBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_isCloudInitialized)
            {
                if (_cloudPreloadTask != null && !_cloudPreloadTask.IsCompleted)
                {
                    await _cloudPreloadTask;
                }
                InitCloudView();
            }

            LocalViewContainer.Visibility = Visibility.Collapsed;
            LocalViewContainer.IsHitTestVisible = false;
            CloudViewContainer.Visibility = Visibility.Visible;
            CloudViewContainer.IsHitTestVisible = true;
            TabLocalBtn.Appearance = ControlAppearance.Secondary;
            TabCloudBtn.Appearance = ControlAppearance.Primary;
        }

        private async Task PreloadCloudCatalogAsync()
        {
            try
            {
                // Cargar el catálogo JSON y decodificar los logos congelados (Freeze) 100% en segundo plano
                // SIN instanciar controles visuales en el hilo UI mientras el usuario está en "Mi Catálogo USB"
                var packages = await Task.Run(() =>
                {
                    var list = CloudCatalogService.LoadCatalog();
                    foreach (var pkg in list)
                    {
                        if (pkg.DisplayLogo == null)
                        {
                            pkg.DisplayLogo = IconHelper.GetCloudLogo(pkg);
                        }
                    }
                    return list;
                });

                if (!_isCloudInitialized && _allCloudPackages.Count == 0)
                {
                    _allCloudPackages = packages;
                }
            }
            catch
            {
                // Fallback silencioso: InitCloudView servirá de respaldo si fuese necesario
            }
        }

        private void InitCloudView()
        {
            if (_isCloudInitialized) return;

            if (_allCloudPackages.Count == 0)
            {
                _allCloudPackages = CloudCatalogService.LoadCatalog();
            }

            foreach (var pkg in _allCloudPackages)
            {
                pkg.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == nameof(CloudPackageItem.IsSelected))
                    {
                        UpdateCloudSelectionCount();
                    }
                };
            }

            RebuildCloudCategoryButtons();
            ApplyCloudFilter();
            UpdateCloudSelectionCount();
            _isCloudInitialized = true;

            // Si algún paquete aún no tenía logo decodificado, cargarlo en segundo plano
            _ = Task.Run(() =>
            {
                foreach (var pkg in _allCloudPackages)
                {
                    if (pkg.DisplayLogo == null)
                    {
                        var logo = IconHelper.GetCloudLogo(pkg);
                        if (logo != null)
                        {
                            Dispatcher.InvokeAsync(() => { pkg.DisplayLogo = logo; }, System.Windows.Threading.DispatcherPriority.Background);
                        }
                    }
                }
            });
        }

        private void CloudSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchCloudFilter = CloudSearchTextBox.Text?.Trim() ?? "";
            ApplyCloudFilter();
        }

        private void RebuildCloudCategoryButtons()
        {
            CloudCategoriesPanel.Children.Clear();

            var categories = new List<string> { "Todas" };
            var distinctCats = _allCloudPackages.Select(p => p.Category).Distinct().OrderBy(c => c);
            categories.AddRange(distinctCats);

            foreach (var cat in categories)
            {
                int count = cat == "Todas"
                    ? _allCloudPackages.Count
                    : _allCloudPackages.Count(p => string.Equals(p.Category, cat, StringComparison.OrdinalIgnoreCase));

                var btn = new Wpf.Ui.Controls.Button
                {
                    Content = cat,
                    Appearance = string.Equals(_selectedCloudCategory, cat, StringComparison.OrdinalIgnoreCase)
                        ? ControlAppearance.Primary
                        : ControlAppearance.Secondary,
                    Tag = cat,
                    Height = 32,
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(12, 0, 12, 0),
                    ToolTip = $"{cat} ({count} paquetes)"
                };
                btn.Click += CloudCategoryBtn_Click;
                CloudCategoriesPanel.Children.Add(btn);
            }

            Dispatcher.InvokeAsync(UpdateCloudCategoriesScrollButtons, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void CloudCategoriesScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
            {
                sv.ScrollToHorizontalOffset(Math.Clamp(sv.HorizontalOffset - (e.Delta * 0.75), 0, sv.ScrollableWidth));
                e.Handled = true;
            }
        }

        private void CloudCategoriesScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateCloudCategoriesScrollButtons();
        }

        private void UpdateCloudCategoriesScrollButtons()
        {
            if (CloudCategoriesScrollViewer == null || CloudCatScrollLeftBtn == null || CloudCatScrollRightBtn == null) return;

            if (CloudCategoriesScrollViewer.ScrollableWidth > 0.5)
            {
                CloudCatScrollLeftBtn.Visibility = CloudCategoriesScrollViewer.HorizontalOffset > 2 ? Visibility.Visible : Visibility.Collapsed;
                CloudCatScrollRightBtn.Visibility = CloudCategoriesScrollViewer.HorizontalOffset < CloudCategoriesScrollViewer.ScrollableWidth - 2 ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                CloudCatScrollLeftBtn.Visibility = Visibility.Collapsed;
                CloudCatScrollRightBtn.Visibility = Visibility.Collapsed;
            }
        }

        private void CloudCatScrollLeftBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CloudCategoriesScrollViewer != null)
            {
                CloudCategoriesScrollViewer.ScrollToHorizontalOffset(Math.Max(0, CloudCategoriesScrollViewer.HorizontalOffset - 200));
            }
        }

        private void CloudCatScrollRightBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CloudCategoriesScrollViewer != null)
            {
                CloudCategoriesScrollViewer.ScrollToHorizontalOffset(Math.Min(CloudCategoriesScrollViewer.ScrollableWidth, CloudCategoriesScrollViewer.HorizontalOffset + 200));
            }
        }

        private void CloudCategoryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Wpf.Ui.Controls.Button btn && btn.Tag is string cat)
            {
                _selectedCloudCategory = cat;
                btn.BringIntoView();

                foreach (var child in CloudCategoriesPanel.Children)
                {
                    if (child is Wpf.Ui.Controls.Button b)
                    {
                        b.Appearance = (b.Tag as string == cat)
                            ? ControlAppearance.Primary
                            : ControlAppearance.Secondary;
                    }
                }

                ApplyCloudFilter();
            }
        }

        private void ApplyCloudFilter()
        {
            _filteredCloudPackages.Clear();

            var query = _allCloudPackages.AsEnumerable();

            if (!_selectedCloudCategory.Equals("Todas", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(p => p.Category.Equals(_selectedCloudCategory, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(_searchCloudFilter))
            {
                query = query.Where(p =>
                    p.Name.Contains(_searchCloudFilter, StringComparison.OrdinalIgnoreCase) ||
                    p.Category.Contains(_searchCloudFilter, StringComparison.OrdinalIgnoreCase) ||
                    (p.Description != null && p.Description.Contains(_searchCloudFilter, StringComparison.OrdinalIgnoreCase)) ||
                    (p.WingetId != null && p.WingetId.Contains(_searchCloudFilter, StringComparison.OrdinalIgnoreCase)));
            }

            _filteredCloudPackages.ReplaceRange(query);

            if (NoCloudResultsPanel != null)
            {
                NoCloudResultsPanel.Visibility = (_filteredCloudPackages.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void SelectEssentialsBtn_Click(object sender, RoutedEventArgs e)
        {
            foreach (var pkg in _allCloudPackages)
            {
                pkg.IsSelected = pkg.IsEssential && pkg.Id != "microsoft_office" && pkg.Id != "microsoft_windows";
            }
            UpdateCloudSelectionCount();
        }

        private void ClearSelectionBtn_Click(object sender, RoutedEventArgs e)
        {
            foreach (var pkg in _allCloudPackages)
            {
                pkg.IsSelected = false;
            }
            UpdateCloudSelectionCount();
        }

        private bool OpenConfigDialogForPackage(CloudPackageItem pkg, DownloadDialogMode mode, out DialogActionTaken actionTaken)
        {
            actionTaken = DialogActionTaken.Cancelled;

            if (pkg.Id == "microsoft_office" || (pkg.Name != null && pkg.Name.StartsWith("Microsoft Office", StringComparison.OrdinalIgnoreCase)))
            {
                var dlg = new OfficeDownloadDialog(mode) { Owner = this };
                if (dlg.ShowDialog() == true && dlg.SelectedOption != null)
                {
                    pkg.DirectUrl = dlg.SelectedOption.DownloadUrl;
                    pkg.FileName = dlg.SelectedOption.FileName;
                    pkg.Description = $"Microsoft {dlg.SelectedOption.Product.DisplayName} ({dlg.SelectedOption.Language.DisplayName})";
                    pkg.Sha256 = null;
                    CloudCatalogService.SaveCatalog(_allCloudPackages);
                    ApplyCloudFilter();
                    actionTaken = dlg.ActionTaken;
                    return true;
                }
                return false;
            }
            else if (pkg.Id == "microsoft_windows" || (pkg.Name != null && pkg.Name.Contains("Windows (ISO", StringComparison.OrdinalIgnoreCase)))
            {
                var dlg = new WindowsDownloadDialog(mode) { Owner = this };
                if (dlg.ShowDialog() == true && dlg.SelectedOption != null)
                {
                    pkg.DirectUrl = dlg.SelectedOption.DownloadUrl;
                    pkg.FileName = dlg.SelectedOption.FileName;
                    pkg.Description = $"{dlg.SelectedOption.Version.DisplayName} ({dlg.SelectedOption.Language.DisplayName} - {dlg.SelectedOption.Architecture})";
                    pkg.Sha256 = null;
                    CloudCatalogService.SaveCatalog(_allCloudPackages);
                    ApplyCloudFilter();
                    actionTaken = dlg.ActionTaken;
                    return true;
                }
                return false;
            }
            return true;
        }

        private void ConfigBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is CloudPackageItem pkg)
            {
                if (OpenConfigDialogForPackage(pkg, DownloadDialogMode.Configure, out var actionTaken))
                {
                    pkg.IsSelected = true;
                    UpdateCloudSelectionCount();
                    if (actionTaken == DialogActionTaken.InstallLocal)
                    {
                        InstallLocalBtn_Click(this, new RoutedEventArgs());
                    }
                    else if (actionTaken == DialogActionTaken.DownloadToUsb)
                    {
                        DownloadToUsbBtn_Click(this, new RoutedEventArgs());
                    }
                }
            }
        }

        private void CloudCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject dep)
            {
                if (FindVisualParent<System.Windows.Controls.CheckBox>(dep) != null)
                {
                    return;
                }
                if (FindVisualParent<System.Windows.Controls.Border>(dep) is Border b && b.Tag as string == "ConfigBadge")
                {
                    return;
                }
            }

            if ((sender as FrameworkElement)?.DataContext is CloudPackageItem pkg)
            {
                bool targetSelected = !pkg.IsSelected;
                if (targetSelected && (pkg.Id == "microsoft_office" || pkg.Id == "microsoft_windows"))
                {
                    if (string.IsNullOrEmpty(pkg.DirectUrl))
                    {
                        if (!OpenConfigDialogForPackage(pkg, DownloadDialogMode.Configure, out var actionTaken))
                        {
                            return;
                        }

                        pkg.IsSelected = true;
                        UpdateCloudSelectionCount();

                        if (actionTaken == DialogActionTaken.InstallLocal)
                        {
                            InstallLocalBtn_Click(this, new RoutedEventArgs());
                            return;
                        }
                        else if (actionTaken == DialogActionTaken.DownloadToUsb)
                        {
                            DownloadToUsbBtn_Click(this, new RoutedEventArgs());
                            return;
                        }
                        return;
                    }
                }

                pkg.IsSelected = targetSelected;
                UpdateCloudSelectionCount();
            }
        }

        private void CloudCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CloudPackageItem pkg)
            {
                if (pkg.IsSelected && (pkg.Id == "microsoft_office" || pkg.Id == "microsoft_windows"))
                {
                    if (string.IsNullOrEmpty(pkg.DirectUrl))
                    {
                        if (!OpenConfigDialogForPackage(pkg, DownloadDialogMode.Configure, out var actionTaken))
                        {
                            pkg.IsSelected = false;
                        }
                        else
                        {
                            UpdateCloudSelectionCount();
                            if (actionTaken == DialogActionTaken.InstallLocal)
                            {
                                InstallLocalBtn_Click(this, new RoutedEventArgs());
                                return;
                            }
                            else if (actionTaken == DialogActionTaken.DownloadToUsb)
                            {
                                DownloadToUsbBtn_Click(this, new RoutedEventArgs());
                                return;
                            }
                        }
                    }
                }
            }
            UpdateCloudSelectionCount();
        }

        private void UpdateCloudSelectionCount()
        {
            var selected = _allCloudPackages.Where(p => p.IsSelected).ToList();
            int count = selected.Count;
            CloudSelectionCountText.Text = $"{count} seleccionado(s)";
            if (count > 0)
            {
                CloudSelectionCountText.ToolTip = "Programas seleccionados:\n• " + string.Join("\n• ", selected.Select(p => $"{p.Name} ({p.Category})"));
            }
            else
            {
                CloudSelectionCountText.ToolTip = null;
            }
            InstallLocalBtn.IsEnabled = !_isCloudBusy && count > 0;
            DownloadToUsbBtn.IsEnabled = !_isCloudBusy && count > 0;
        }

        private async void InstallLocalBtn_Click(object sender, RoutedEventArgs e)
        {
            var selected = _allCloudPackages.Where(p => p.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Selecciona al menos un programa para instalar.", "Sin selección", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Si se seleccionó Microsoft Office y aún no está configurado, configurar versión/modalidad antes de continuar
            var officePkg = selected.FirstOrDefault(p => p.Id == "microsoft_office" || (p.Name != null && p.Name.StartsWith("Microsoft Office", StringComparison.OrdinalIgnoreCase)));
            if (officePkg != null && string.IsNullOrEmpty(officePkg.DirectUrl))
            {
                if (!OpenConfigDialogForPackage(officePkg, DownloadDialogMode.InstallLocal, out _))
                {
                    officePkg.IsSelected = false;
                    selected.Remove(officePkg);
                    UpdateCloudSelectionCount();
                }
            }

            // Si se seleccionó Windows ISO y aún no está configurado, configurar versión/enlace antes de continuar
            var winPkg = selected.FirstOrDefault(p => p.Id == "microsoft_windows" || (p.Name != null && p.Name.Contains("Windows (ISO", StringComparison.OrdinalIgnoreCase)));
            if (winPkg != null && string.IsNullOrEmpty(winPkg.DirectUrl))
            {
                if (!OpenConfigDialogForPackage(winPkg, DownloadDialogMode.InstallLocal, out _))
                {
                    winPkg.IsSelected = false;
                    selected.Remove(winPkg);
                    UpdateCloudSelectionCount();
                }
            }

            if (selected.Count == 0)
            {
                return;
            }

            string sampleNames = string.Join("\n• ", selected.Select(p => p.Name));
            var confirm = MessageBox.Show(
                this,
                $"Se iniciará la instalación de {selected.Count} programa(s) en este equipo (usando WinGet o instalador oficial, que puede requerir interacción o permisos de administrador):\n\n• {sampleNames}\n\n¿Deseas continuar?",
                "Confirmación de Instalación",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            _cloudCts?.Dispose();
            _cloudCts = new CancellationTokenSource();
            var ct = _cloudCts.Token;

            SetCloudBusyState(true);
            CloudProgressBar.Visibility = Visibility.Visible;
            CloudProgressBar.IsIndeterminate = true;

            int successCount = 0;
            int total = selected.Count;
            bool wasCancelled = false;

            for (int i = 0; i < total; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                var pkg = selected[i];
                pkg.IsBusy = true;
                pkg.Status = "Instalando...";
                CloudStatusText.Text = $"Instalando {pkg.Name} ({i + 1}/{total})...";

                var result = await CloudInstallerService.InstallOnLocalMachineAsync(pkg, msg =>
                {
                    Dispatcher.InvokeAsync(() => { CloudStatusText.Text = msg; });
                }, ct);

                pkg.IsBusy = false;
                if (result.Success)
                {
                    pkg.Status = "Instalado";
                    pkg.ErrorMessage = null;
                    pkg.StatusDetail = result.Message;
                    pkg.IsSelected = false;
                    successCount++;
                }
                else if (ct.IsCancellationRequested)
                {
                    pkg.Status = "Cancelado";
                    pkg.ErrorMessage = null;
                    pkg.StatusDetail = "Instalación cancelada por el usuario.";
                    wasCancelled = true;
                    break;
                }
                else
                {
                    pkg.Status = "Fallo";
                    pkg.ErrorMessage = result.Message;
                    pkg.StatusDetail = $"Error: {result.Message}";
                }
            }

            CloudProgressBar.Visibility = Visibility.Collapsed;
            SetCloudBusyState(false);
            UpdateCloudSelectionCount();

            if (wasCancelled)
            {
                CloudStatusText.Text = $"Instalación cancelada ({successCount} de {total} completados).";
                return;
            }

            CloudStatusText.Text = $"Instalación finalizada: {successCount} de {total} programas instalados.";

            if (total - successCount > 0)
            {
                var errors = selected.Where(p => !string.IsNullOrEmpty(p.ErrorMessage)).Select(p => $"• {p.Name}: {p.ErrorMessage}");
                MessageBox.Show(
                    this,
                    $"Proceso completado.\n\n• Exitosos: {successCount}\n• Fallidos: {total - successCount}\n\nDetalle:\n{string.Join("\n", errors)}",
                    "Instalación Completada",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(
                    this,
                    $"Proceso completado.\n\n• Exitosos: {successCount}\n• Fallidos: {total - successCount}",
                    "Instalación Completada",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private async void DownloadToUsbBtn_Click(object sender, RoutedEventArgs e)
        {
            var selected = _allCloudPackages.Where(p => p.IsSelected).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Selecciona al menos un programa para descargar al USB.", "Sin selección", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Si se seleccionó Microsoft Office y aún no está configurado, configurar versión/modalidad antes de continuar
            var officePkg = selected.FirstOrDefault(p => p.Id == "microsoft_office" || (p.Name != null && p.Name.StartsWith("Microsoft Office", StringComparison.OrdinalIgnoreCase)));
            if (officePkg != null && string.IsNullOrEmpty(officePkg.DirectUrl))
            {
                if (!OpenConfigDialogForPackage(officePkg, DownloadDialogMode.DownloadToUsb, out _))
                {
                    officePkg.IsSelected = false;
                    selected.Remove(officePkg);
                    UpdateCloudSelectionCount();
                }
            }

            // Si se seleccionó Windows ISO y aún no está configurado, configurar versión/enlace antes de continuar
            var winPkg = selected.FirstOrDefault(p => p.Id == "microsoft_windows" || (p.Name != null && p.Name.Contains("Windows (ISO", StringComparison.OrdinalIgnoreCase)));
            if (winPkg != null && string.IsNullOrEmpty(winPkg.DirectUrl))
            {
                if (!OpenConfigDialogForPackage(winPkg, DownloadDialogMode.DownloadToUsb, out _))
                {
                    winPkg.IsSelected = false;
                    selected.Remove(winPkg);
                    UpdateCloudSelectionCount();
                }
            }

            if (selected.Count == 0)
            {
                return;
            }

            string sampleNames = string.Join("\n• ", selected.Select(p => p.Name));
            var confirm = MessageBox.Show(
                this,
                $"Se descargarán {selected.Count} programa(s) organizados por categoría en tu memoria USB:\n\n• {sampleNames}\n\nSe registrarán automáticamente en tu catálogo de herramientas para ejecutarse desde NexusTools.\n\n¿Deseas comenzar la descarga?",
                "Descargar a USB",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            _cloudCts?.Dispose();
            _cloudCts = new CancellationTokenSource();
            var ct = _cloudCts.Token;

            SetCloudBusyState(true);
            CloudProgressBar.Visibility = Visibility.Visible;
            CloudProgressBar.IsIndeterminate = false;
            CloudProgressBar.Value = 0;

            int successCount = 0;
            int total = selected.Count;
            bool wasCancelled = false;
            var newlyDownloadedTools = new List<ToolItem>();

            for (int i = 0; i < total; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    wasCancelled = true;
                    break;
                }

                var pkg = selected[i];
                pkg.IsBusy = true;
                pkg.Status = "Descargando...";
                CloudStatusText.Text = $"Descargando {pkg.Name} ({i + 1}/{total})...";

                var progress = new Progress<double>(val =>
                {
                    pkg.Progress = val;
                    CloudProgressBar.Value = val;
                });

                var (success, msg, savedPath) = await CloudInstallerService.DownloadToUsbAsync(pkg, progress, ct);

                pkg.IsBusy = false;
                if (success && !string.IsNullOrEmpty(savedPath) && File.Exists(savedPath))
                {
                    pkg.Status = pkg.IsPortable ? "Portable en USB" : "Instalador en USB";
                    pkg.ErrorMessage = null;
                    pkg.StatusDetail = msg;
                    pkg.IsSelected = false;
                    successCount++;

                    // Registrar o actualizar en _allTools
                    string relPath = PortableManager.GetRelativePath(savedPath);

                    var existingTool = _allTools.FirstOrDefault(t =>
                        t.Command.Equals(relPath, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(t.Name, pkg.Name, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(pkg.Id) && VersionService.CanonicalizeName(t.Name).Equals(VersionService.CanonicalizeName(pkg.Id), StringComparison.OrdinalIgnoreCase)));

                    if (existingTool != null)
                    {
                        existingTool.Name = pkg.Name;
                        existingTool.Command = relPath;
                        existingTool.FileExists = true;
                        existingTool.Category = pkg.Category ?? "General";
                        existingTool.Description = pkg.Description;
                        existingTool.Architecture = BinaryArchitectureHelper.DetectArchitecture(savedPath);
                        newlyDownloadedTools.Add(existingTool);
                    }
                    else
                    {
                        var newTool = new ToolItem
                        {
                            Name = pkg.Name,
                            Command = relPath,
                            FileExists = true,
                            Category = pkg.Category ?? "General",
                            Description = pkg.Description,
                            Architecture = BinaryArchitectureHelper.DetectArchitecture(savedPath),
                            Icon = "auto"
                        };
                        _allTools.Add(newTool);
                        newlyDownloadedTools.Add(newTool);
                    }

                    ConfigService.AddCategory(pkg.Category ?? "General");
                }
                else if (ct.IsCancellationRequested)
                {
                    pkg.Status = "Cancelado";
                    pkg.ErrorMessage = null;
                    pkg.StatusDetail = "Descarga cancelada por el usuario.";
                    pkg.Progress = 0;
                    wasCancelled = true;
                    break;
                }
                else
                {
                    pkg.Status = "Error";
                    pkg.ErrorMessage = msg;
                    pkg.StatusDetail = string.IsNullOrWhiteSpace(msg) ? "Error desconocido durante la descarga." : msg;
                }
            }

            if (newlyDownloadedTools.Count > 0)
            {
                ConfigService.SaveConfig(_allTools);
                RebuildCategoryButtons();
                ApplyFilter();

                // Extraer iconos de las nuevas herramientas en segundo plano
                _ = Task.Run(() =>
                {
                    foreach (var tool in newlyDownloadedTools)
                    {
                        var icon = IconHelper.GetIcon(tool.Command, tool.Icon);
                        if (icon != null)
                        {
                            Dispatcher.InvokeAsync(() => { tool.DisplayIcon = icon; });
                        }
                    }
                });
            }

            CloudProgressBar.Visibility = Visibility.Collapsed;
            SetCloudBusyState(false);
            UpdateCloudSelectionCount();

            if (wasCancelled)
            {
                CloudStatusText.Text = $"Descarga cancelada ({successCount} de {total} guardados en el USB).";
                return;
            }

            CloudStatusText.Text = $"Descargas finalizadas: {successCount} de {total} guardados en el USB.";

            if (total - successCount > 0)
            {
                var errors = selected.Where(p => !string.IsNullOrEmpty(p.ErrorMessage)).Select(p => $"• {p.Name}: {p.ErrorMessage}");
                MessageBox.Show(
                    this,
                    $"Se descargaron {successCount} de {total} herramientas.\n\nDetalle de incidencias:\n{string.Join("\n", errors)}",
                    "Descarga a USB",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else
            {
                MessageBox.Show(
                    this,
                    $"Se descargaron y organizaron {successCount} herramienta(s) por categoría en tu memoria USB.\n\nYa están disponibles y listas para ejecutarse en la pestaña 'Mi Catálogo USB'.",
                    "Descarga a USB Completada",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void SetCloudBusyState(bool isBusy)
        {
            _isCloudBusy = isBusy;
            InstallLocalBtn.IsEnabled = !isBusy;
            DownloadToUsbBtn.IsEnabled = !isBusy;
            SelectEssentialsBtn.IsEnabled = !isBusy;
            ClearSelectionBtn.IsEnabled = !isBusy;
            AddCloudPackageBtn.IsEnabled = !isBusy;
            CloudSearchTextBox.IsEnabled = !isBusy;
            if (CancelCloudBtn != null)
            {
                CancelCloudBtn.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
                CancelCloudBtn.IsEnabled = isBusy;
            }
        }

        private void CancelCloudBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_cloudCts != null && !_cloudCts.IsCancellationRequested)
            {
                CancelCloudBtn.IsEnabled = false;
                CloudStatusText.Text = "Cancelando operación en curso...";
                try { _cloudCts.Cancel(); } catch { }
            }
        }

        private void AddCloudPackageBtn_Click(object sender, RoutedEventArgs e)
        {
            var existingCats = _allCloudPackages.Select(p => p.Category).Distinct().ToList();
            var dialog = new AddEditCloudPackageDialog(null, existingCats) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.ResultPackage != null)
            {
                var newPkg = dialog.ResultPackage;
                newPkg.PropertyChanged += (s, ev) =>
                {
                    if (ev.PropertyName == nameof(CloudPackageItem.IsSelected))
                    {
                        UpdateCloudSelectionCount();
                    }
                };

                _allCloudPackages.Add(newPkg);
                var (saved, saveErr) = CloudCatalogService.SaveCatalog(_allCloudPackages);
                RebuildCloudCategoryButtons();
                ApplyCloudFilter();

                if (!saved)
                {
                    MessageBox.Show(
                        this,
                        $"El programa '{newPkg.Name}' se añadió a la vista actual, pero ocurrió un error al escribir en la memoria USB:\n\n{saveErr}\n\nVerifica que la unidad USB no tenga activada la protección contra escritura física o permisos restringidos.",
                        "Aviso de Almacenamiento",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else
                {
                    MessageBox.Show(
                        this,
                        $"¡'{newPkg.Name}' ha sido añadido al catálogo en la nube con éxito!",
                        "Programa Añadido",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
        }

        private void CloudCard_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is CloudPackageItem pkg)
            {
                _currentContextCloudPkg = pkg;
            }
        }

        private CloudPackageItem? GetContextCloudPackage(object sender)
        {
            if (sender is FrameworkElement fe)
            {
                if (fe.DataContext is CloudPackageItem direct) return direct;
                if (fe.Parent is ContextMenu cm && (cm.PlacementTarget as FrameworkElement)?.DataContext is CloudPackageItem targetPkg)
                    return targetPkg;
            }
            return _currentContextCloudPkg;
        }

        private void ContextConfigureCloudPackage_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextCloudPackage(sender) is CloudPackageItem pkg)
            {
                if (pkg.Id == "microsoft_office" || (pkg.Name != null && pkg.Name.StartsWith("Microsoft Office", StringComparison.OrdinalIgnoreCase)) ||
                    pkg.Id == "microsoft_windows" || (pkg.Name != null && pkg.Name.Contains("Windows (ISO", StringComparison.OrdinalIgnoreCase)))
                {
                    if (OpenConfigDialogForPackage(pkg, DownloadDialogMode.Configure, out var actionTaken))
                    {
                        pkg.IsSelected = true;
                        UpdateCloudSelectionCount();
                        if (actionTaken == DialogActionTaken.InstallLocal)
                        {
                            InstallLocalBtn_Click(this, new RoutedEventArgs());
                        }
                        else if (actionTaken == DialogActionTaken.DownloadToUsb)
                        {
                            DownloadToUsbBtn_Click(this, new RoutedEventArgs());
                        }
                    }
                }
                else
                {
                    ContextEditCloudPackage_Click(sender, e);
                }
            }
        }

        private void ContextEditCloudPackage_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextCloudPackage(sender) is CloudPackageItem pkg)
            {
                var existingCats = _allCloudPackages.Select(p => p.Category).Distinct().ToList();
                var dialog = new AddEditCloudPackageDialog(pkg, existingCats) { Owner = this };
                if (dialog.ShowDialog() == true)
                {
                    var (saved, saveErr) = CloudCatalogService.SaveCatalog(_allCloudPackages);
                    RebuildCloudCategoryButtons();
                    ApplyCloudFilter();

                    if (!saved)
                    {
                        MessageBox.Show(
                            this,
                            $"Los cambios en '{pkg.Name}' se aplicaron en la pantalla, pero no pudieron guardarse en la memoria USB:\n\n{saveErr}",
                            "Error al Guardar",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
            }
        }

        private void ContextDeleteCloudPackage_Click(object sender, RoutedEventArgs e)
        {
            if (GetContextCloudPackage(sender) is CloudPackageItem pkg)
            {
                var res = MessageBox.Show(
                    this,
                    $"¿Estás seguro de que deseas eliminar '{pkg.Name}' del catálogo de descargas en la nube?",
                    "Confirmar Eliminación",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res == MessageBoxResult.Yes)
                {
                    _allCloudPackages.Remove(pkg);
                    var (saved, saveErr) = CloudCatalogService.SaveCatalog(_allCloudPackages);
                    RebuildCloudCategoryButtons();
                    ApplyCloudFilter();
                    UpdateCloudSelectionCount();

                    if (!saved)
                    {
                        MessageBox.Show(
                            this,
                            $"El programa se removió de la vista, pero no se pudo actualizar el archivo en la memoria USB:\n\n{saveErr}",
                            "Error al Guardar",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                }
            }
        }

        // ========================================================
        // --- DETECCIÓN Y ACTUALIZACIÓN DE VERSIONES LOCALES ---
        // ========================================================

        private async void CheckUpdatesBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_allTools.Count == 0)
            {
                MessageBox.Show(this, "No tienes herramientas registradas para comprobar actualizaciones.", "Catálogo Vacío", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            CheckUpdatesBtn.IsEnabled = false;
            ScanPortableBtn.IsEnabled = false;
            StatusText.Text = "Comprobando versiones de las herramientas...";

            if (_allCloudPackages.Count == 0)
            {
                _allCloudPackages = CloudCatalogService.LoadCatalog();
            }

            var updatableCandidates = _allTools
                .Where(t => !t.IgnoreUpdates && !t.IsIso && !t.IsWebCommand)
                .ToList();

            var updatesBag = new System.Collections.Concurrent.ConcurrentBag<(ToolItem Tool, CloudPackageItem Package, string LatestVer, string? DlUrl, string? ExpectedSha)>();
            int checkedCount = 0;
            int totalCandidates = updatableCandidates.Count;

            await Parallel.ForEachAsync(
                updatableCandidates,
                new ParallelOptions { MaxDegreeOfParallelism = 4 },
                async (tool, ct) =>
                {
                    int current = Interlocked.Increment(ref checkedCount);
                    _ = Dispatcher.InvokeAsync(() =>
                    {
                        StatusText.Text = $"Comprobando versiones ({current}/{totalCandidates}): {tool.Name}...";
                    });

                    // 1. Detectar o reconciliar versión local real (incluyendo descripción para instaladores tipo stub)
                    var detected = VersionService.DetectLocalVersion(tool);
                    if (detected != null && detected != tool.LocalVersion)
                    {
                        await Dispatcher.InvokeAsync(() => { tool.LocalVersion = detected; });
                    }

                    // 2. Buscar paquete correspondiente en el catálogo de la nube
                    var pkg = VersionService.FindMatchingCloudPackage(tool, _allCloudPackages);
                    if (pkg != null)
                    {
                        await Dispatcher.InvokeAsync(() => { tool.IsCheckingUpdate = true; });

                        var (latestVer, dlUrl, sha256) = await VersionService.GetLatestVersionAsync(pkg, ct);
                        if (!string.IsNullOrWhiteSpace(latestVer))
                        {
                            bool hasUpdate = VersionService.IsNewerVersion(latestVer, tool.LocalVersion);

                            await Dispatcher.InvokeAsync(() =>
                            {
                                tool.LatestVersion = latestVer;
                                tool.HasUpdate = hasUpdate;
                                tool.IsCheckingUpdate = false;
                            });

                            if (hasUpdate)
                            {
                                updatesBag.Add((tool, pkg, latestVer, dlUrl, sha256));
                            }
                        }
                        else
                        {
                            await Dispatcher.InvokeAsync(() => { tool.IsCheckingUpdate = false; });
                        }
                    }
                });

            var updatesFound = updatesBag.OrderBy(u => u.Tool.Name).ToList();

            CheckUpdatesBtn.IsEnabled = true;
            ScanPortableBtn.IsEnabled = true;
            StatusText.Text = "Modo Portable";

            if (updatesFound.Count > 0)
            {
                var dlg = new UpdatesAvailableDialog(updatesFound) { Owner = this };
                bool? confirmed = dlg.ShowDialog();

                if (dlg.AnyIgnoreChanged)
                {
                    ConfigService.SaveConfig(_allTools);
                    ApplyFilter();
                }

                if (confirmed == true && dlg.SelectedUpdates.Count > 0)
                {
                    await PerformBatchToolUpdatesAsync(dlg.SelectedUpdates);
                }
            }
            else
            {
                StatusText.Text = "✓ Todas tus herramientas están al día";
                MessageBox.Show(
                    this,
                    "¡Todas tus herramientas están al día!\n\nNo se encontraron versiones más recientes en internet para los programas analizados.",
                    "Herramientas al Día",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private async Task PerformBatchToolUpdatesAsync(List<(ToolItem Tool, CloudPackageItem Package, string LatestVer, string? DlUrl, string? ExpectedSha)> updates)
        {
            if (_isUpdatingLocalTools) return;
            _isUpdatingLocalTools = true;

            CheckUpdatesBtn.IsEnabled = false;
            ScanPortableBtn.IsEnabled = false;

            int success = 0;
            int total = updates.Count;

            _activeUpdateTools.ReplaceRange(updates.Select(u => u.Tool));
            foreach (var u in updates)
            {
                u.Tool.IsUpdating = false;
                u.Tool.UpdateProgress = 0;
                u.Tool.UpdateStatusText = $"En cola (v{u.LatestVer})";
            }

            LocalUpdateProgressBar.Value = 0;
            LocalUpdateProgressBar.Visibility = Visibility.Visible;
            UpdateDetailsHeaderText.Text = $"Descargando actualizaciones (0/{total})";

            try
            {
                for (int i = 0; i < total; i++)
                {
                    var item = updates[i];
                    int currentIdx = i;

                    item.Tool.IsUpdating = true;
                    item.Tool.UpdateProgress = 0;
                    item.Tool.UpdateStatusText = $"Preparando descarga de v{item.LatestVer}...";
                    StatusText.Text = $"Actualizando {item.Tool.Name} ({i + 1}/{total}) — 0% (toca para ver detalles)";
                    UpdateDetailsHeaderText.Text = $"Actualizando ({i + 1}/{total}): {item.Tool.Name}";

                    string url = item.DlUrl ?? item.Package.DirectUrl ?? "";
                    string? expectedSha = item.ExpectedSha;
                    if (string.IsNullOrWhiteSpace(url))
                    {
                        var (_, freshUrl, freshSha) = await VersionService.GetLatestVersionAsync(item.Package);
                        url = freshUrl ?? "";
                        expectedSha = freshSha ?? expectedSha;
                    }

                    var progressReporter = new Progress<double>(pct =>
                    {
                        item.Tool.UpdateProgress = pct;
                        item.Tool.UpdateStatusText = pct >= 99.5
                            ? $"Verificando e instalando v{item.LatestVer}..."
                            : $"Descargando v{item.LatestVer} ({pct:F0}%)...";

                        double overallPct = ((currentIdx + (pct / 100.0)) / total) * 100.0;
                        LocalUpdateProgressBar.Value = overallPct;
                        StatusText.Text = $"Actualizando {item.Tool.Name} ({currentIdx + 1}/{total}) — {pct:F0}%";
                        UpdateDetailsHeaderText.Text = $"Descargando ({currentIdx + 1}/{total}) — Total: {overallPct:F0}%";
                    });

                    var (ok, msg) = await VersionService.UpdateToolAsync(item.Tool, item.Package, url, progressReporter, expectedSha256: expectedSha);
                    item.Tool.IsUpdating = false;

                    if (ok)
                    {
                        success++;
                        item.Tool.UpdateProgress = 100;
                        item.Tool.UpdateStatusText = $"✓ Actualizado a v{item.Tool.LocalVersion}";
                    }
                    else
                    {
                        item.Tool.UpdateStatusText = $"✕ Error: {msg}";
                    }

                    LocalUpdateProgressBar.Value = ((double)(i + 1) / total) * 100.0;
                }

                UpdateDetailsHeaderText.Text = $"Actualización completada ({success}/{total})";
                ConfigService.SaveConfig(_allTools);
                CloudCatalogService.SaveCatalog(_allCloudPackages);
                ApplyFilter();

                MessageBox.Show(
                    this,
                    $"Actualización finalizada.\n\n• Herramientas actualizadas: {success} de {total}\n\nLas nuevas versiones ya están listas en tu USB.",
                    "Actualización Completada",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            finally
            {
                _isUpdatingLocalTools = false;
                LocalUpdateProgressBar.Visibility = Visibility.Collapsed;
                CheckUpdatesBtn.IsEnabled = true;
                ScanPortableBtn.IsEnabled = true;
                StatusText.Text = $"Modo Portable | {_allTools.Count} herramientas ({_filteredTools.Count} visibles)";
            }
        }

        private async void ContextUpdateTool_Click(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingLocalTools) return;

            if (GetContextTool(sender) is ToolItem tool)
            {
                if (_allCloudPackages.Count == 0)
                {
                    _allCloudPackages = CloudCatalogService.LoadCatalog();
                }

                var pkg = VersionService.FindMatchingCloudPackage(tool, _allCloudPackages);
                if (pkg == null)
                {
                    MessageBox.Show(this, "No se encontró el paquete correspondiente en el catálogo de la nube.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var singleCandidate = new List<(ToolItem Tool, CloudPackageItem Package, string LatestVer, string? DlUrl, string? ExpectedSha)>
                {
                    (tool, pkg, tool.LatestVersion ?? "nueva", null, null)
                };

                var dlg = new UpdatesAvailableDialog(singleCandidate) { Owner = this };
                bool? confirmed = dlg.ShowDialog();

                if (dlg.AnyIgnoreChanged)
                {
                    ConfigService.SaveConfig(_allTools);
                    ApplyFilter();
                }

                if (confirmed != true || dlg.SelectedUpdates.Count == 0) return;

                _isUpdatingLocalTools = true;
                _activeUpdateTools.ReplaceRange(new[] { tool });
                tool.IsUpdating = true;
                tool.UpdateProgress = 0;
                tool.UpdateStatusText = $"Preparando descarga de v{tool.LatestVersion}...";

                LocalUpdateProgressBar.Value = 0;
                LocalUpdateProgressBar.Visibility = Visibility.Visible;
                StatusText.Text = $"Actualizando {tool.Name} — 0% (toca para ver detalles)";
                UpdateDetailsHeaderText.Text = $"Actualizando {tool.Name}";

                try
                {
                    var (_, dlUrl, freshSha) = await VersionService.GetLatestVersionAsync(pkg);
                    string url = dlUrl ?? pkg.DirectUrl ?? "";

                    var progressReporter = new Progress<double>(pct =>
                    {
                        tool.UpdateProgress = pct;
                        tool.UpdateStatusText = pct >= 99.5
                            ? $"Verificando e instalando v{tool.LatestVersion}..."
                            : $"Descargando v{tool.LatestVersion} ({pct:F0}%)...";

                        LocalUpdateProgressBar.Value = pct;
                        StatusText.Text = $"Actualizando {tool.Name} — {pct:F0}%";
                        UpdateDetailsHeaderText.Text = $"Descargando {tool.Name}: {pct:F0}%";
                    });

                    var (ok, msg) = await VersionService.UpdateToolAsync(tool, pkg, url, progressReporter, expectedSha256: freshSha);
                    tool.IsUpdating = false;

                    if (ok)
                    {
                        tool.UpdateProgress = 100;
                        tool.UpdateStatusText = $"✓ Actualizado a v{tool.LocalVersion}";
                        UpdateDetailsHeaderText.Text = $"Actualización completada (1/1)";
                        ConfigService.SaveConfig(_allTools);
                        CloudCatalogService.SaveCatalog(_allCloudPackages);
                        ApplyFilter();
                        MessageBox.Show(this, $"¡'{tool.Name}' ha sido actualizado con éxito a la versión {tool.LocalVersion}!", "Actualizado", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        tool.UpdateStatusText = $"✕ Error: {msg}";
                        UpdateDetailsHeaderText.Text = $"Error al actualizar {tool.Name}";
                        MessageBox.Show(this, msg, "Error al actualizar", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                finally
                {
                    _isUpdatingLocalTools = false;
                    LocalUpdateProgressBar.Visibility = Visibility.Collapsed;
                    StatusText.Text = $"Modo Portable | {_allTools.Count} herramientas ({_filteredTools.Count} visibles)";
                }
            }
        }

        private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject? parentObject = System.Windows.Media.VisualTreeHelper.GetParent(child);
            if (parentObject == null) return null;
            if (parentObject is T parent) return parent;
            return FindVisualParent<T>(parentObject);
        }
    }
}