using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class PortableScanner
    {
        public static List<ToolItem> ScanUnindexedTools(List<ToolItem> existingTools)
        {
            var unindexed = new List<ToolItem>();
            string portableDir = ConfigService.PortableAppsDir;

            if (!Directory.Exists(portableDir))
                return unindexed;

            // Conjunto normalizado de comandos existentes para búsqueda rápida
            var existingCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existingCanonical = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void RegisterExisting(string? cmd)
            {
                if (string.IsNullOrWhiteSpace(cmd)) return;
                string norm = cmd.Trim().Replace('/', '\\');
                existingCommands.Add(norm);

                string fn = Path.GetFileName(norm);
                if (!string.IsNullOrWhiteSpace(fn))
                {
                    existingCommands.Add(fn);
                    string canon = VersionService.CanonicalizeName(fn);
                    if (!string.IsNullOrWhiteSpace(canon))
                    {
                        existingCanonical.Add(canon);
                    }
                }

                // Si apunta a una subcarpeta, registrar también el nombre de la subcarpeta raíz y de categoría dentro de PortableApps
                if (norm.StartsWith("PortableApps\\", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = norm.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        existingCommands.Add($"PortableApps\\{parts[1]}");
                        existingCommands.Add(parts[1]);
                    }
                    if (parts.Length >= 3)
                    {
                        existingCommands.Add($"PortableApps\\{parts[1]}\\{parts[2]}");
                        existingCommands.Add(parts[2]);
                    }
                }
            }

            foreach (var t in existingTools)
            {
                RegisterExisting(t.Command);
                RegisterExisting(t.Command32);
                if (!string.IsNullOrWhiteSpace(t.Name))
                {
                    string canonName = VersionService.CanonicalizeName(t.Name);
                    if (!string.IsNullOrWhiteSpace(canonName))
                    {
                        existingCanonical.Add(canonName);
                    }
                }
            }

            // Cargar lista de categorías conocidas para identificar subcarpetas organizadoras
            var knownCategories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void AddCategoryAlias(string cat)
            {
                if (string.IsNullOrWhiteSpace(cat)) return;
                string clean = ConfigService.FixMojibake(cat.Trim());
                knownCategories[clean] = clean;
                // Add unaccented variant
                string unaccented = clean
                    .Replace("á", "a").Replace("é", "e").Replace("í", "i").Replace("ó", "o").Replace("ú", "u")
                    .Replace("Á", "A").Replace("É", "E").Replace("Í", "I").Replace("Ó", "O").Replace("Ú", "U");
                if (!knownCategories.ContainsKey(unaccented))
                {
                    knownCategories[unaccented] = clean;
                }
            }

            var defaultCategories = new[]
            {
                "Drivers", "Hardware", "Navegadores", "Mantenimiento", "Seguridad",
                "Ofimática", "Redes", "Multimedia", "Utilidades", "Activadores",
                "General", "Diagnostico & Pro", "Diagnostico", "Juegos", "Desarrollo",
                "Herramientas Microsoft", "Ofimatica & PDF", "Ofimática & PDF", "Sistemas Operativos",
                "Navegadores & Internet", "Drivers & Controladores", "Seguridad & Antivirus",
                "Mantenimiento & Limpieza", "Hardware & Diagnostico", "Utilidades & Sistema",
                "Multimedia & Diseno", "Desarrollo & Programacion", "Juegos & Emuladores",
                "Activadores & Licencias", "Juegos & Launchers", "Comunicaciones"
            };
            foreach (var d in defaultCategories) AddCategoryAlias(d);

            foreach (var cat in ConfigService.LoadCategories())
            {
                AddCategoryAlias(cat);
            }

            // 1. Escanear carpetas de herramientas y de categorías dentro de PortableApps
            try
            {
                var directories = Directory.GetDirectories(portableDir);
                foreach (var dir in directories)
                {
                    var dirInfo = new DirectoryInfo(dir);
                    string dirName = dirInfo.Name;

                    // Ignorar carpetas del sistema o de control de versiones
                    if (dirName.StartsWith(".") || dirName.Equals(".github", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Si la carpeta es una carpeta de categoría (o contiene múltiples ejecutables directos)
                    var directFiles = Directory.GetFiles(dir, "*.exe")
                        .Concat(Directory.GetFiles(dir, "*.msi"))
                        .Concat(Directory.GetFiles(dir, "*.bat"))
                        .Concat(Directory.GetFiles(dir, "*.cmd"))
                        .Concat(Directory.GetFiles(dir, "*.ps1"))
                        .Concat(Directory.GetFiles(dir, "*.iso"))
                        .Concat(Directory.GetFiles(dir, "*.img"))
                        .ToList();

                    bool hasCatAlias = knownCategories.TryGetValue(dirName, out var canonicalCatName);
                    string targetCategory = hasCatAlias && !string.IsNullOrWhiteSpace(canonicalCatName) ? canonicalCatName : dirName;

                    // Una subcarpeta solo se considera contenedor de categoría si su nombre corresponde legítimamente a una categoría conocida
                    bool isCategoryContainer = hasCatAlias;

                    if (isCategoryContainer)
                    {
                        // A. Registrar cada archivo ejecutable dentro de la subcarpeta de categoría
                        foreach (var file in directFiles)
                        {
                            string fileName = Path.GetFileName(file);
                            string relFile = PortableManager.GetRelativePath(file);

                            if (!existingCommands.Contains(relFile) && !existingCommands.Contains(fileName))
                            {
                                string fileCanon = VersionService.CanonicalizeName(fileName);
                                if (!string.IsNullOrWhiteSpace(fileCanon) && existingCanonical.Contains(fileCanon))
                                {
                                    continue;
                                }
                                string cleanName = CleanToolName(Path.GetFileNameWithoutExtension(fileName));
                                string? arch = BinaryArchitectureHelper.DetectArchitecture(relFile);

                                unindexed.Add(new ToolItem
                                {
                                    Name = cleanName,
                                    Command = relFile,
                                    Architecture = arch,
                                    Category = targetCategory, // Vinculación directa con la categoría del directorio
                                    Icon = "auto",
                                    Description = $"Detectado automáticamente en {targetCategory}"
                                });
                            }
                        }

                        // B. Registrar también subcarpetas dentro de esta categoría (ej. PortableApps\Drivers\Snappy\)
                        var subDirs = Directory.GetDirectories(dir);
                        foreach (var sub in subDirs)
                        {
                            string subName = Path.GetFileName(sub);
                            if (subName.StartsWith(".")) continue;

                            string relSub = PortableManager.GetRelativePath(sub);
                            if (!existingCommands.Contains(relSub) && !existingCommands.Contains(subName))
                            {
                                string? mainExe = ProcessRunner.FindExecutableInFolder(sub);
                                if (mainExe != null)
                                {
                                    string finalCmd = PortableManager.GetRelativePath(mainExe);
                                    if (!existingCommands.Contains(finalCmd) && !existingCommands.Contains(Path.GetFileName(finalCmd)))
                                    {
                                        string? cmd32 = null;
                                        string? arch = null;
                                        var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(sub);
                                        if (p64 != null && p32 != null)
                                        {
                                            finalCmd = p64;
                                            cmd32 = p32;
                                            arch = "Dual";
                                        }
                                        else
                                        {
                                            arch = BinaryArchitectureHelper.DetectArchitecture(finalCmd);
                                        }

                                        unindexed.Add(new ToolItem
                                        {
                                            Name = CleanToolName(subName),
                                            Command = finalCmd,
                                            Command32 = cmd32,
                                            Architecture = arch,
                                            Category = targetCategory,
                                            Icon = "auto",
                                            Description = $"Detectado automáticamente en {targetCategory}\\{subName}"
                                        });
                                    }
                                }
                            }
                        }

                        continue;
                    }

                    string relFolder = $"PortableApps\\{dirName}";

                    // Si ninguna herramienta registrada usa esta carpeta
                    bool isRegistered = existingCommands.Contains(relFolder) ||
                                        existingCommands.Contains(dirName) ||
                                        existingCommands.Any(cmd =>
                                            cmd.Equals(relFolder, StringComparison.OrdinalIgnoreCase) ||
                                            cmd.StartsWith(relFolder + "\\", StringComparison.OrdinalIgnoreCase));

                    if (!isRegistered)
                    {
                        // Buscar ejecutable o lanzador principal y detectar arquitectura dual
                        string? mainExe = ProcessRunner.FindExecutableInFolder(dir);
                        if (mainExe == null)
                        {
                            // Si la carpeta no contiene ningún ejecutable o es una carpeta vacía, NUNCA registrar como herramienta
                            continue;
                        }

                        string finalCmd = PortableManager.GetRelativePath(mainExe);
                        string? cmd32 = null;
                        string? arch = null;

                        var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(dir);
                        if (p64 != null && p32 != null)
                        {
                            finalCmd = p64;
                            cmd32 = p32;
                            arch = "Dual";
                        }
                        else
                        {
                            arch = BinaryArchitectureHelper.DetectArchitecture(finalCmd);
                        }

                        string cleanName = CleanToolName(dirName);
                        string category = ConfigService.InferCategory(cleanName, finalCmd);

                        unindexed.Add(new ToolItem
                        {
                            Name = cleanName,
                            Command = finalCmd,
                            Command32 = cmd32,
                            Architecture = arch,
                            Category = category,
                            Icon = "auto",
                            Description = $"Detectado automáticamente en {dirName}"
                        });
                    }
                }
            }
            catch (Exception ex) { Debug.WriteLine($"[PortableScanner] Error escaneando carpetas: {ex.Message}"); }

            // 2. Escanear archivos ejecutables sueltos directamente en PortableApps
            try
            {
                var files = Directory.GetFiles(portableDir, "*.exe")
                    .Concat(Directory.GetFiles(portableDir, "*.bat"))
                    .Concat(Directory.GetFiles(portableDir, "*.cmd"))
                    .Concat(Directory.GetFiles(portableDir, "*.ps1"))
                    .Concat(Directory.GetFiles(portableDir, "*.iso"))
                    .Concat(Directory.GetFiles(portableDir, "*.img"));

                foreach (var file in files)
                {
                    string fileName = Path.GetFileName(file);
                    string relFile = $"PortableApps\\{fileName}";

                    if (!existingCommands.Contains(relFile) && !existingCommands.Contains(fileName))
                    {
                        string fileCanon = VersionService.CanonicalizeName(fileName);
                        if (!string.IsNullOrWhiteSpace(fileCanon) && existingCanonical.Contains(fileCanon))
                        {
                            continue;
                        }
                        string cleanName = CleanToolName(Path.GetFileNameWithoutExtension(fileName));
                        string category = ConfigService.InferCategory(cleanName, relFile);
                        string? arch = BinaryArchitectureHelper.DetectArchitecture(relFile);

                        unindexed.Add(new ToolItem
                        {
                            Name = cleanName,
                            Command = relFile,
                            Architecture = arch,
                            Category = category,
                            Icon = "auto",
                            Description = "Detectado automáticamente en PortableApps"
                        });
                    }
                }
            }
            catch (Exception ex) { Debug.WriteLine($"[PortableScanner] Error escaneando archivos sueltos: {ex.Message}"); }

            return unindexed;
        }

        public static string CleanToolName(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return "Herramienta";

            string clean = rawName;
            // Remover sufijos comunes como -main, _x64, -x86, Portable, v1.0, etc.
            clean = Regex.Replace(clean, @"(?i)[-_]main$", "");
            clean = Regex.Replace(clean, @"(?i)[-_]master$", "");
            clean = Regex.Replace(clean, @"(?i)[-_]x(64|86)$", "");
            clean = Regex.Replace(clean, @"(?i)[-_]v?\d+(\.\d+)*$", "");
            clean = Regex.Replace(clean, @"(?i)Portable$", "");
            clean = clean.Replace('_', ' ').Replace('-', ' ').Trim();

            if (string.IsNullOrWhiteSpace(clean)) clean = rawName;
            return clean;
        }
    }
}
