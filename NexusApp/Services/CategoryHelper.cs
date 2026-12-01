using System;
using System.Collections.Generic;
using Wpf.Ui.Controls;

namespace NexusTools.Services
{
    public class CategoryIconOption
    {
        public SymbolRegular Symbol { get; set; }
        public string Key { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;

        public CategoryIconOption(SymbolRegular symbol, string key, string label)
        {
            Symbol = symbol;
            Key = key;
            Label = label;
        }
    }

    public static class CategoryHelper
    {
        public static readonly List<CategoryIconOption> AvailableIcons = new()
        {
            new CategoryIconOption(SymbolRegular.Earth24, "Earth24", "Navegadores / Web"),
            new CategoryIconOption(SymbolRegular.HeartPulse24, "HeartPulse24", "Diagnóstico / Salud"),
            new CategoryIconOption(SymbolRegular.DesktopPulse24, "DesktopPulse24", "Hardware / PC"),
            new CategoryIconOption(SymbolRegular.Globe24, "Globe24", "Redes / Conectividad"),
            new CategoryIconOption(SymbolRegular.Shield24, "Shield24", "Seguridad / Protección"),
            new CategoryIconOption(SymbolRegular.Wrench24, "Wrench24", "Mantenimiento"),
            new CategoryIconOption(SymbolRegular.Broom24, "Broom24", "Limpieza"),
            new CategoryIconOption(SymbolRegular.Code24, "Code24", "Desarrollo / Código"),
            new CategoryIconOption(SymbolRegular.Games24, "Games24", "Juegos / Emulación"),
            new CategoryIconOption(SymbolRegular.Document24, "Document24", "Ofimática / Documentos"),
            new CategoryIconOption(SymbolRegular.Video24, "Video24", "Multimedia / Video"),
            new CategoryIconOption(SymbolRegular.Flash24, "Flash24", "Optimización / Rendimiento"),
            new CategoryIconOption(SymbolRegular.Folder24, "Folder24", "Archivos / Almacenamiento"),
            new CategoryIconOption(SymbolRegular.Settings24, "Settings24", "Ajustes / Sistema"),
            new CategoryIconOption(SymbolRegular.Search24, "Search24", "Análisis / Auditoría"),
            new CategoryIconOption(SymbolRegular.Box24, "Box24", "Caja / Utilidades"),
            new CategoryIconOption(SymbolRegular.Tag24, "Tag24", "Etiqueta General")
        };

        public static SymbolRegular GetCategoryIcon(string category, string? explicitIcon = null)
        {
            // 1. Si tiene un icono explícito guardado
            if (!string.IsNullOrWhiteSpace(explicitIcon))
            {
                if (Enum.TryParse<SymbolRegular>(explicitIcon, true, out var parsed))
                    return parsed;
            }

            if (string.IsNullOrWhiteSpace(category))
                return SymbolRegular.Tag24;

            string c = category.Trim().ToLowerInvariant();

            if (c == "todas") return SymbolRegular.Apps24;
            if (c.Contains("manten")) return SymbolRegular.Wrench24;
            if (c.Contains("red") || c.Contains("network")) return SymbolRegular.Globe24;
            if (c.Contains("segur") || c.Contains("antivirus") || c.Contains("sec")) return SymbolRegular.Shield24;
            if (c.Contains("limp") || c.Contains("clean")) return SymbolRegular.Broom24;
            if (c.Contains("navega") || c.Contains("browser") || c.Contains("web")) return SymbolRegular.Earth24;
            if (c.Contains("diag") || c.Contains("test") || c.Contains("salud")) return SymbolRegular.HeartPulse24;
            if (c.Contains("hard") || c.Contains("pc") || c.Contains("cpu")) return SymbolRegular.DesktopPulse24;
            if (c.Contains("desarr") || c.Contains("code") || c.Contains("dev")) return SymbolRegular.Code24;
            if (c.Contains("juego") || c.Contains("game")) return SymbolRegular.Games24;
            if (c.Contains("multi") || c.Contains("video") || c.Contains("audio")) return SymbolRegular.Video24;
            if (c.Contains("doc") || c.Contains("ofi") || c.Contains("office")) return SymbolRegular.Document24;

            return SymbolRegular.Tag24;
        }

        public static bool IsDefaultCategory(string category)
        {
            string c = category.Trim().ToLowerInvariant();
            return c is "mantenimiento" or "redes" or "seguridad" or "limpieza" or "general";
        }
    }
}
