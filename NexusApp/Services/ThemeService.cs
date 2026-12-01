using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace NexusTools.Services
{
    /// <summary>
    /// Servicio encargado de sincronizar el tema visual (Oscuro / Claro) y actualizar
    /// la paleta de pinceles de alto contraste de la interfaz.
    /// </summary>
    public static class ThemeService
    {
        public static ApplicationTheme ToggleTheme(ResourceDictionary resources, Wpf.Ui.Controls.Button? themeToggleBtn = null)
        {
            var currentTheme = ApplicationThemeManager.GetAppTheme();
            var nextTheme = (currentTheme == ApplicationTheme.Dark)
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark;

            ApplyBadgePalette(resources, nextTheme, themeToggleBtn);
            ApplicationThemeManager.Apply(nextTheme);
            return nextTheme;
        }

        public static void ApplyBadgePalette(
            ResourceDictionary resources,
            ApplicationTheme theme,
            Wpf.Ui.Controls.Button? themeToggleBtn = null)
        {
            bool isDark = (theme == ApplicationTheme.Dark);

            if (isDark)
            {
                if (themeToggleBtn != null)
                {
                    themeToggleBtn.Icon = new SymbolIcon(SymbolRegular.WeatherSunny24);
                    themeToggleBtn.ToolTip = "Modo actual: Oscuro (Clic para cambiar a Claro)";
                }

                // Modo Oscuro: Azul oscuro profundo con texto celeste brillante nítido
                SetBrushColor(resources, "BadgeBackgroundBrush", Color.FromRgb(23, 37, 84));
                SetBrushColor(resources, "BadgeBorderBrush", Color.FromRgb(30, 58, 138));
                SetBrushColor(resources, "BadgeForegroundBrush", Color.FromRgb(56, 189, 248));

                // Badges de arquitectura estándar (x64, x86, Universal) en Modo Oscuro
                SetBrushColor(resources, "ArchBadgeBackgroundBrush", Color.FromRgb(30, 41, 59));
                SetBrushColor(resources, "ArchBadgeBorderBrush", Color.FromRgb(51, 65, 85));
                SetBrushColor(resources, "ArchBadgeForegroundBrush", Color.FromRgb(148, 163, 184));

                // Badges de arquitectura Dual (x86 / x64) en Modo Oscuro
                SetBrushColor(resources, "DualBadgeBackgroundBrush", Color.FromRgb(15, 47, 68));
                SetBrushColor(resources, "DualBadgeBorderBrush", Color.FromRgb(2, 132, 199));
                SetBrushColor(resources, "DualBadgeForegroundBrush", Color.FromRgb(56, 189, 248));

                // Badges de imagen ISO en Modo Oscuro
                SetBrushColor(resources, "IsoBadgeBackgroundBrush", Color.FromRgb(46, 16, 101));
                SetBrushColor(resources, "IsoBadgeBorderBrush", Color.FromRgb(88, 28, 135));
                SetBrushColor(resources, "IsoBadgeForegroundBrush", Color.FromRgb(192, 132, 252));

                // Badges de la Nube: Instalador en Modo Oscuro
                SetBrushColor(resources, "InstallerBadgeBackgroundBrush", Color.FromRgb(30, 41, 59));
                SetBrushColor(resources, "InstallerBadgeBorderBrush", Color.FromRgb(71, 85, 105));
                SetBrushColor(resources, "InstallerBadgeForegroundBrush", Color.FromRgb(148, 163, 184));

                // Badges de la Nube: Portable en Modo Oscuro
                SetBrushColor(resources, "PortableBadgeBackgroundBrush", Color.FromRgb(6, 78, 59));
                SetBrushColor(resources, "PortableBadgeBorderBrush", Color.FromRgb(16, 185, 129));
                SetBrushColor(resources, "PortableBadgeForegroundBrush", Color.FromRgb(110, 231, 183));

                // Badges de la Nube: Esencial en Modo Oscuro
                SetBrushColor(resources, "EssentialBadgeBackgroundBrush", Color.FromRgb(30, 58, 138));
                SetBrushColor(resources, "EssentialBadgeBorderBrush", Color.FromRgb(59, 130, 246));
                SetBrushColor(resources, "EssentialBadgeForegroundBrush", Color.FromRgb(147, 197, 253));
            }
            else
            {
                if (themeToggleBtn != null)
                {
                    themeToggleBtn.Icon = new SymbolIcon(SymbolRegular.WeatherMoon24);
                    themeToggleBtn.ToolTip = "Modo actual: Claro (Clic para cambiar a Oscuro)";
                }

                // Modo Claro: Azul pastel suave con texto azul zafiro oscuro nítido
                SetBrushColor(resources, "BadgeBackgroundBrush", Color.FromRgb(224, 242, 254));
                SetBrushColor(resources, "BadgeBorderBrush", Color.FromRgb(186, 230, 253));
                SetBrushColor(resources, "BadgeForegroundBrush", Color.FromRgb(2, 132, 199));

                // Badges de arquitectura estándar en Modo Claro
                SetBrushColor(resources, "ArchBadgeBackgroundBrush", Color.FromRgb(241, 245, 249));
                SetBrushColor(resources, "ArchBadgeBorderBrush", Color.FromRgb(203, 213, 225));
                SetBrushColor(resources, "ArchBadgeForegroundBrush", Color.FromRgb(71, 85, 105));

                // Badges de arquitectura Dual en Modo Claro
                SetBrushColor(resources, "DualBadgeBackgroundBrush", Color.FromRgb(224, 242, 254));
                SetBrushColor(resources, "DualBadgeBorderBrush", Color.FromRgb(125, 211, 252));
                SetBrushColor(resources, "DualBadgeForegroundBrush", Color.FromRgb(3, 105, 161));

                // Badges de imagen ISO en Modo Claro
                SetBrushColor(resources, "IsoBadgeBackgroundBrush", Color.FromRgb(243, 232, 255));
                SetBrushColor(resources, "IsoBadgeBorderBrush", Color.FromRgb(233, 213, 255));
                SetBrushColor(resources, "IsoBadgeForegroundBrush", Color.FromRgb(126, 34, 206));

                // Badges de la Nube: Instalador en Modo Claro
                SetBrushColor(resources, "InstallerBadgeBackgroundBrush", Color.FromRgb(241, 245, 249));
                SetBrushColor(resources, "InstallerBadgeBorderBrush", Color.FromRgb(203, 213, 225));
                SetBrushColor(resources, "InstallerBadgeForegroundBrush", Color.FromRgb(51, 65, 85));

                // Badges de la Nube: Portable en Modo Claro
                SetBrushColor(resources, "PortableBadgeBackgroundBrush", Color.FromRgb(236, 253, 245));
                SetBrushColor(resources, "PortableBadgeBorderBrush", Color.FromRgb(167, 243, 208));
                SetBrushColor(resources, "PortableBadgeForegroundBrush", Color.FromRgb(4, 120, 87));

                // Badges de la Nube: Esencial en Modo Claro
                SetBrushColor(resources, "EssentialBadgeBackgroundBrush", Color.FromRgb(254, 243, 199));
                SetBrushColor(resources, "EssentialBadgeBorderBrush", Color.FromRgb(253, 230, 138));
                SetBrushColor(resources, "EssentialBadgeForegroundBrush", Color.FromRgb(180, 83, 9));
            }
        }

        private static void SetBrushColor(ResourceDictionary resources, string resourceKey, Color color)
        {
            if (resources[resourceKey] is SolidColorBrush brush && !brush.IsFrozen)
            {
                brush.Color = color;
            }
            else
            {
                resources[resourceKey] = new SolidColorBrush(color);
            }
        }
    }
}

