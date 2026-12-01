using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class ConfigService
    {
        private const string ConfigFileName = "launcher_config.json";

        public static string AppBaseDir => PortableManager.BaseDirectory;
        public static string PortableAppsDir => Path.Combine(AppBaseDir, "PortableApps");

        // Ahora el archivo de configuración se guarda dentro de PortableApps para mantener la raíz limpia
        public static string ConfigPath => Path.Combine(PortableAppsDir, ConfigFileName);

        public static List<ToolItem> LoadConfig()
        {
            if (!Directory.Exists(PortableAppsDir))
            {
                try { Directory.CreateDirectory(PortableAppsDir); } catch { }
            }

            string path = ConfigPath;
            string rootLegacyPath = Path.Combine(AppBaseDir, ConfigFileName);

            // Migración automática: Si existe en la raíz pero aún no en PortableApps, moverlo
            if (!File.Exists(path) && File.Exists(rootLegacyPath))
            {
                try
                {
                    File.Move(rootLegacyPath, path, overwrite: true);
                }
                catch { }
            }

            // 1. Intentar cargar el archivo principal (una lista vacía [] es válida)
            if (File.Exists(path))
            {
                var loaded = TryDeserializeConfig(path);
                if (loaded != null)
                    return loaded;
            }

            // 2. Fallback de recuperación: Solo si el archivo principal está ausente o corrupto (loaded == null)
            string backupPath = path + ".bak";
            if (File.Exists(backupPath))
            {
                Debug.WriteLine("[ConfigService] Restaurando catálogo desde copia de seguridad .bak...");
                var fromBackup = TryDeserializeConfig(backupPath);
                if (fromBackup != null)
                {
                    try { File.Copy(backupPath, path, overwrite: true); } catch { }
                    return fromBackup;
                }
            }

            return new List<ToolItem>();
        }

        private static List<ToolItem>? TryDeserializeConfig(string filePath)
        {
            try
            {
                if (!File.Exists(filePath)) return null;
                string json = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;

                var items = JsonSerializer.Deserialize<List<ToolItem>>(json);
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        if (string.IsNullOrWhiteSpace(item.Category) || item.Category.Equals("General", StringComparison.OrdinalIgnoreCase))
                            item.Category = InferCategory(item.Name ?? "", item.Command ?? "");

                        if (item.Description != null)
                            item.Description = FixMojibake(item.Description);

                        if (item.Name != null)
                            item.Name = FixMojibake(item.Name);

                        if (item.Category != null)
                            item.Category = FixMojibake(item.Category);
                    }

                    items.RemoveAll(item =>
                    {
                        if (string.IsNullOrWhiteSpace(item.Command)) return true;
                        if (item.IsWebCommand) return false;

                        string fullPath = Path.IsPathRooted(item.Command) ? item.Command : Path.Combine(AppBaseDir, item.Command);
                        if (Directory.Exists(fullPath) && !File.Exists(fullPath))
                        {
                            string? exe = ProcessRunner.FindExecutableInFolder(fullPath);
                            if (exe == null)
                            {
                                // Carpeta vacía o sin ejecutable: descartar herramienta fantasma
                                return true;
                            }
                            else
                            {
                                item.Command = PortableManager.GetRelativePath(exe);
                            }
                        }
                        return false;
                    });

                    return items;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfigService] Error deserializando '{filePath}': {ex.Message}");
            }
            return null;
        }

        public static string FixMojibake(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            string fixedText = text.Replace("automÃ¡ticamente", "automáticamente")
                       .Replace("autom\u01dfticamente", "automáticamente")
                       .Replace("autom\u01edticamente", "automáticamente")
                       .Replace("autom\ufffdticamente", "automáticamente")
                       .Replace("Ofim\u01edtica", "Ofimática")
                       .Replace("Ofim\u01dftica", "Ofimática")
                       .Replace("Ofim\ufffdtica", "Ofimática")
                       .Replace("Ofimï¿½tica", "Ofimática")
                       .Replace("OfimÃ¡tica", "Ofimática")
                       .Replace("Ofimtica", "Ofimática")
                       .Replace("r\u01edtico", "rápido")
                       .Replace("r\u01edpido", "rápido")
                       .Replace("r\u01dfpido", "rápido")
                       .Replace("r\ufffdpido", "rápido")
                       .Replace("rÃ¡pido", "rápido")
                       .Replace("Ã¡", "á")
                       .Replace("Ã©", "é")
                       .Replace("Ã­", "í")
                       .Replace("Ã³", "ó")
                       .Replace("Ãº", "ú")
                       .Replace("Ã±", "ñ")
                       .Replace("Ã‘", "Ñ")
                       .Replace("Ã\u0081", "Á")
                       .Replace("Ã\u0089", "É")
                       .Replace("Ã\u008d", "Í")
                       .Replace("Ã\u0093", "Ó")
                       .Replace("Ã\u009a", "Ú")
                       .Replace("Ã¼", "ü");

            // Si aún quedan secuencias típicas de UTF-8 leído como ISO-8859-1 (ej. "Ã" o "Â")
            if (fixedText.Contains('Ã') || fixedText.Contains('Â'))
            {
                try
                {
                    byte[] latin1Bytes = System.Text.Encoding.Latin1.GetBytes(fixedText);
                    string decoded = System.Text.Encoding.UTF8.GetString(latin1Bytes);
                    if (!decoded.Contains('\uFFFD'))
                    {
                        fixedText = decoded;
                    }
                }
                catch { }
            }

            return fixedText;
        }

        public static void SaveConfig(List<ToolItem> tools)
        {
            if (!Directory.Exists(PortableAppsDir))
            {
                try { Directory.CreateDirectory(PortableAppsDir); } catch { }
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            string json = JsonSerializer.Serialize(tools, options);

            // Guardado atómico: escribir en .tmp y rotar con respaldo .bak
            string tempPath = ConfigPath + ".tmp";
            string backupPath = ConfigPath + ".bak";

            try
            {
                File.WriteAllText(tempPath, json, System.Text.Encoding.UTF8);

                if (File.Exists(ConfigPath))
                {
                    try { File.Copy(ConfigPath, backupPath, overwrite: true); } catch { }
                    File.Move(tempPath, ConfigPath, overwrite: true);
                }
                else
                {
                    File.Move(tempPath, ConfigPath);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfigService] Error en guardado atómico: {ex.Message}");
                try { File.WriteAllText(ConfigPath, json, System.Text.Encoding.UTF8); } catch { }
            }

            // Limpieza: Asegurar que no quede un archivo residual en la raíz
            string rootLegacyPath = Path.Combine(AppBaseDir, ConfigFileName);
            if (File.Exists(rootLegacyPath))
            {
                try { File.Delete(rootLegacyPath); } catch { }
            }
        }

        /// <summary>
        /// Organiza los archivos ejecutables y carpetas de herramientas dentro de PortableApps en subcarpetas
        /// según su categoría (ej: PortableApps\Redes\*, PortableApps\Varios\*, etc.) y actualiza sus rutas relativas.
        /// También reubica automáticamente archivos o carpetas si el usuario cambió la categoría de una herramienta.
        /// </summary>
        public static bool OrganizeToolsIntoCategoryFolders(List<ToolItem> tools)
        {
            if (!Directory.Exists(PortableAppsDir)) return false;

            bool modified = false;

            // Conjunto de nombres de carpetas que corresponden a categorías conocidas
            var knownCatDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "Drivers", "Hardware", "Navegadores", "Mantenimiento", "Seguridad", "Limpieza",
                "Ofimática", "Ofimatica", "Redes", "Multimedia", "Utilidades", "Activadores",
                "General", "Diagnostico & Pro", "Diagnóstico", "Diagnostico", "Juegos", "Desarrollo",
                "Herramientas Microsoft", "Juegos & Launchers", "Comunicaciones", "Copias de Seguridad", "Varios"
            };

            foreach (var cat in LoadCategories(tools))
            {
                knownCatDirs.Add(PortableManager.SanitizeCategoryName(cat));
            }
            foreach (var t in tools)
            {
                if (!string.IsNullOrWhiteSpace(t.Category))
                {
                    knownCatDirs.Add(PortableManager.SanitizeCategoryName(t.Category));
                }
            }

            foreach (var tool in tools)
            {
                if (string.IsNullOrWhiteSpace(tool.Command) || tool.IsWebCommand) continue;

                string norm = tool.Command.Replace('/', '\\').Trim();
                if (!norm.StartsWith("PortableApps\\", StringComparison.OrdinalIgnoreCase))
                    continue;

                var parts = norm.Split('\\', StringSplitOptions.RemoveEmptyEntries);
                string targetCatName = PortableManager.SanitizeCategoryName(tool.Category);
                string targetCategoryDir = PortableManager.GetCategoryDirectory(tool.Category);

                // CASO 1: Archivo o carpeta suelta directamente en la raíz de PortableApps (ej: PortableApps\Parsec_Windows.exe)
                if (parts.Length == 2)
                {
                    string itemName = parts[1];
                    string oldFullPath = Path.Combine(AppBaseDir, norm);

                    if (File.Exists(oldFullPath))
                    {
                        string newFullPath = Path.Combine(targetCategoryDir, itemName);
                        if (!oldFullPath.Equals(newFullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                if (File.Exists(newFullPath)) File.Delete(newFullPath);
                                File.Move(oldFullPath, newFullPath);
                                tool.Command = PortableManager.GetRelativePath(newFullPath);
                                modified = true;
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[ConfigService] No se pudo mover '{itemName}': {ex.Message}");
                            }
                        }
                    }
                    else if (Directory.Exists(oldFullPath) &&
                             !knownCatDirs.Contains(itemName) &&
                             !ToolCatalogSanitizerService.KnownSuiteFolderNames.Contains(itemName, StringComparer.OrdinalIgnoreCase))
                    {
                        string newDirPath = Path.Combine(targetCategoryDir, itemName);
                        if (!oldFullPath.Equals(newDirPath, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                MoveDirectorySafe(oldFullPath, newDirPath);
                                tool.Command = PortableManager.GetRelativePath(newDirPath);
                                modified = true;
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[ConfigService] No se pudo mover carpeta '{itemName}': {ex.Message}");
                            }
                        }
                    }
                }
                // CASO 2: PortableApps\<SubCarpeta>\<Archivo> (parts.Length == 3)
                else if (parts.Length == 3)
                {
                    string subFolder = parts[1];
                    string fileName = parts[2];

                    // Si ya está dentro de la carpeta de su categoría actual, no hacer nada
                    if (subFolder.Equals(targetCatName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    // 2A: Estaba en OTRA carpeta de categoría (ej. PortableApps\General\app.exe) y el usuario cambió su categoría a "Redes"
                    if (knownCatDirs.Contains(subFolder))
                    {
                        string oldFullPath = Path.Combine(AppBaseDir, norm);
                        if (File.Exists(oldFullPath))
                        {
                            string newFullPath = Path.Combine(targetCategoryDir, fileName);
                            if (!oldFullPath.Equals(newFullPath, StringComparison.OrdinalIgnoreCase))
                            {
                                try
                                {
                                    if (File.Exists(newFullPath)) File.Delete(newFullPath);
                                    File.Move(oldFullPath, newFullPath);
                                    tool.Command = PortableManager.GetRelativePath(newFullPath);
                                    modified = true;
                                }
                                catch (Exception ex)
                                {
                                    Debug.WriteLine($"[ConfigService] No se pudo reubicar '{fileName}' a '{targetCatName}': {ex.Message}");
                                }
                            }
                        }
                    }
                    // 2B: Es una carpeta dedicada de un programa suelta en la raíz de PortableApps (ej. PortableApps\JW Library\WTLSetup.exe)
                    else if (!ToolCatalogSanitizerService.KnownSuiteFolderNames.Contains(subFolder, StringComparer.OrdinalIgnoreCase))
                    {
                        string oldFolderFullPath = Path.Combine(PortableAppsDir, subFolder);
                        string newFolderFullPath = Path.Combine(targetCategoryDir, subFolder);

                        if (Directory.Exists(oldFolderFullPath) && !oldFolderFullPath.Equals(newFolderFullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                MoveDirectorySafe(oldFolderFullPath, newFolderFullPath);
                                string newExeFullPath = Path.Combine(newFolderFullPath, fileName);
                                tool.Command = PortableManager.GetRelativePath(newExeFullPath);

                                if (!string.IsNullOrWhiteSpace(tool.Command32))
                                {
                                    string fn32 = Path.GetFileName(tool.Command32);
                                    string newExe32 = Path.Combine(newFolderFullPath, fn32);
                                    if (File.Exists(newExe32))
                                    {
                                        tool.Command32 = PortableManager.GetRelativePath(newExe32);
                                    }
                                }
                                modified = true;
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[ConfigService] No se pudo mover carpeta dedicada '{subFolder}' a '{targetCatName}': {ex.Message}");
                            }
                        }
                    }
                }
                // CASO 3: PortableApps\<ViejaCategoria>\<CarpetaPrograma>\... (parts.Length >= 4) y el usuario cambió la categoría
                else if (parts.Length >= 4)
                {
                    string oldCatFolder = parts[1];
                    string progFolder = parts[2];

                    if (!oldCatFolder.Equals(targetCatName, StringComparison.OrdinalIgnoreCase) && knownCatDirs.Contains(oldCatFolder))
                    {
                        string oldProgDir = Path.Combine(PortableAppsDir, oldCatFolder, progFolder);
                        string newProgDir = Path.Combine(targetCategoryDir, progFolder);

                        if (Directory.Exists(oldProgDir) && !oldProgDir.Equals(newProgDir, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                MoveDirectorySafe(oldProgDir, newProgDir);
                                string relativeInsideProg = string.Join("\\", parts.Skip(3));
                                string newExeFullPath = Path.Combine(newProgDir, relativeInsideProg);
                                tool.Command = PortableManager.GetRelativePath(newExeFullPath);
                                modified = true;
                            }
                            catch (Exception ex)
                            {
                                Debug.WriteLine($"[ConfigService] No se pudo reubicar carpeta '{progFolder}' a '{targetCatName}': {ex.Message}");
                            }
                        }
                    }
                }
            }

            // Migrar también archivos huérfanos que hayan quedado en la carpeta temporal Installers
            string installersDir = Path.Combine(AppBaseDir, "Installers");
            if (Directory.Exists(installersDir))
            {
                try
                {
                    var installerFiles = Directory.GetFiles(installersDir);
                    foreach (var insFile in installerFiles)
                    {
                        string fileName = Path.GetFileName(insFile);
                        string inferredCat = InferCategory(Path.GetFileNameWithoutExtension(fileName), fileName);
                        string targetCatDir = PortableManager.GetCategoryDirectory(inferredCat);
                        string newPath = Path.Combine(targetCatDir, fileName);

                        if (File.Exists(newPath)) File.Delete(newPath);
                        File.Move(insFile, newPath);

                        string rel = PortableManager.GetRelativePath(newPath);
                        if (!tools.Any(t => t.Command.Equals(rel, StringComparison.OrdinalIgnoreCase)))
                        {
                            tools.Add(new ToolItem
                            {
                                Name = PortableScanner.CleanToolName(Path.GetFileNameWithoutExtension(fileName)),
                                Command = rel,
                                Category = inferredCat,
                                Description = $"Instalador en USB ({inferredCat})",
                                Architecture = BinaryArchitectureHelper.DetectArchitecture(newPath),
                                Icon = "auto"
                            });
                            modified = true;
                        }
                    }

                    if (Directory.GetFileSystemEntries(installersDir).Length == 0)
                    {
                        Directory.Delete(installersDir);
                    }
                }
                catch { }
            }

            if (modified)
            {
                SaveConfig(tools);
            }

            return modified;
        }

        private static void MoveDirectorySafe(string sourceDir, string destDir)
        {
            if (Directory.Exists(destDir))
            {
                PortableManager.CopyDirectorySafe(sourceDir, destDir, cleanOrphans: false);
                try { Directory.Delete(sourceDir, recursive: true); } catch { }
            }
            else
            {
                string? parent = Path.GetDirectoryName(destDir);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                {
                    Directory.CreateDirectory(parent);
                }
                Directory.Move(sourceDir, destDir);
            }
        }

        private const string CategoriesFileName = "categories.json";
        public static string CategoriesPath => Path.Combine(PortableAppsDir, CategoriesFileName);

        public static List<CategoryInfo> LoadCategoryInfos(List<ToolItem>? currentTools = null)
        {
            var defaultInfos = new List<CategoryInfo>
            {
                new CategoryInfo("Mantenimiento", "Wrench24"),
                new CategoryInfo("Redes", "Globe24"),
                new CategoryInfo("Seguridad", "Shield24"),
                new CategoryInfo("Limpieza", "Broom24"),
                new CategoryInfo("General", "Tag24")
            };

            var result = new List<CategoryInfo>(defaultInfos);

            if (File.Exists(CategoriesPath))
            {
                try
                {
                    string json = File.ReadAllText(CategoriesPath, System.Text.Encoding.UTF8);
                    List<CategoryInfo>? customInfos = null;
                    try
                    {
                        customInfos = JsonSerializer.Deserialize<List<CategoryInfo>>(json);
                    }
                    catch
                    {
                        var legacyStrings = JsonSerializer.Deserialize<List<string>>(json);
                        if (legacyStrings != null)
                        {
                            customInfos = legacyStrings.Select(s => new CategoryInfo(s)).ToList();
                        }
                    }

                    if (customInfos != null)
                    {
                        foreach (var ci in customInfos)
                        {
                            if (!string.IsNullOrWhiteSpace(ci.Name))
                            {
                                string cleanName = FixMojibake(ci.Name.Trim());
                                var existing = result.FirstOrDefault(c => c.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase));
                                if (existing != null)
                                {
                                    if (!string.IsNullOrWhiteSpace(ci.Icon))
                                        existing.Icon = ci.Icon;
                                }
                                else
                                {
                                    result.Add(new CategoryInfo(cleanName, ci.Icon));
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (currentTools != null)
            {
                foreach (var tool in currentTools)
                {
                    if (!string.IsNullOrWhiteSpace(tool.Category))
                    {
                        string cleanCat = FixMojibake(tool.Category.Trim());
                        if (!result.Any(c => c.Name.Equals(cleanCat, StringComparison.OrdinalIgnoreCase)))
                        {
                            result.Add(new CategoryInfo(cleanCat));
                        }
                    }
                }
            }

            // Filtrar cualquier categoría fantasma que coincida con carpetas de suites
            result.RemoveAll(c => ToolCatalogSanitizerService.KnownSuiteFolderNames.Any(inv => string.Equals(c.Name, inv, StringComparison.OrdinalIgnoreCase)));

            return result;
        }

        public static List<string> LoadCategories(List<ToolItem>? currentTools = null)
        {
            return LoadCategoryInfos(currentTools).Select(c => c.Name).ToList();
        }

        public static void SaveCategoryInfos(List<CategoryInfo> categories)
        {
            try
            {
                if (!Directory.Exists(PortableAppsDir))
                {
                    Directory.CreateDirectory(PortableAppsDir);
                }

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                };
                string json = JsonSerializer.Serialize(categories, options);

                string tempPath = CategoriesPath + ".tmp";
                string backupPath = CategoriesPath + ".bak";

                File.WriteAllText(tempPath, json, System.Text.Encoding.UTF8);
                if (File.Exists(CategoriesPath))
                {
                    try { File.Copy(CategoriesPath, backupPath, overwrite: true); } catch { }
                    File.Move(tempPath, CategoriesPath, overwrite: true);
                }
                else
                {
                    File.Move(tempPath, CategoriesPath);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ConfigService] Error guardando categorías: {ex.Message}");
                try { File.WriteAllText(CategoriesPath, JsonSerializer.Serialize(categories), System.Text.Encoding.UTF8); } catch { }
            }
        }

        public static void SaveCategories(List<string> categories)
        {
            var list = categories.Select(c => new CategoryInfo(c)).ToList();
            SaveCategoryInfos(list);
        }

        public static void AddOrUpdateCategory(string name, string? icon = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            string clean = name.Trim();
            var list = LoadCategoryInfos();
            var existing = list.FirstOrDefault(c => c.Name.Equals(clean, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (!string.IsNullOrWhiteSpace(icon))
                    existing.Icon = icon;
            }
            else
            {
                list.Add(new CategoryInfo(clean, icon));
            }
            SaveCategoryInfos(list);
        }

        public static void AddCategory(string category)
        {
            AddOrUpdateCategory(category, null);
        }

        public static void RenameCategory(string oldName, string newName, string? icon, List<ToolItem> tools)
        {
            if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName)) return;
            string oldClean = oldName.Trim();
            string newClean = newName.Trim();

            var list = LoadCategoryInfos();
            var existing = list.FirstOrDefault(c => c.Name.Equals(oldClean, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.Name = newClean;
                if (!string.IsNullOrWhiteSpace(icon)) existing.Icon = icon;
            }
            else
            {
                list.Add(new CategoryInfo(newClean, icon));
            }
            SaveCategoryInfos(list);

            // Actualizar herramientas que usaban el nombre viejo
            bool modifiedTools = false;
            foreach (var t in tools)
            {
                if (string.Equals(t.Category, oldClean, StringComparison.OrdinalIgnoreCase))
                {
                    t.Category = newClean;
                    modifiedTools = true;
                }
            }
            if (modifiedTools)
            {
                SaveConfig(tools);
            }
        }

        public static void RemoveCategory(string category)
        {
            if (string.IsNullOrWhiteSpace(category)) return;
            string clean = category.Trim();
            var list = LoadCategoryInfos();
            int removed = list.RemoveAll(c => c.Name.Equals(clean, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                SaveCategoryInfos(list);
            }
        }

        public static string InferCategory(string name, string cmd)
        {
            string text = (name + " " + cmd).ToLowerInvariant();

            // Activadores (usar límite de palabra para evitar falsos positivos con "Thomas", "Christmas", etc.)
            if (text.Contains("activ") || Regex.IsMatch(text, @"\bmas\b") || text.Contains("kms") || text.Contains("license") || text.Contains("licencia"))
                return "Activadores";

            // Drivers e Impresoras
            if (text.Contains("driver") || text.Contains("chip") || text.Contains("snappy") || text.Contains("kminst") ||
                text.Contains("laserjet") || text.Contains("impresora") || text.Contains("print") || text.Contains("tsc") ||
                text.Contains("booster") || text.Contains("realtek") || text.Contains("nvidia") || text.Contains("amd") ||
                text.Contains("intel") || text.Contains("synaptics") || text.Contains("touchpad"))
                return "Drivers";

            // Navegadores
            if (text.Contains("chrome") || text.Contains("firefox") || text.Contains("brave") || text.Contains("edge") ||
                text.Contains("opera") || text.Contains("tor") || text.Contains("browser") || text.Contains("navega") || text.Contains("vivaldi"))
                return "Navegadores";

            // Diagnóstico y Monitoreo
            if (text.Contains("diag") || text.Contains("crystal") || text.Contains("hwinfo") || text.Contains("hwi") ||
                text.Contains("aida") || text.Contains("cpu-z") || text.Contains("gpuz") || text.Contains("gpu-z") ||
                text.Contains("bench") || text.Contains("stress") || text.Contains("health") || text.Contains("memtest") ||
                text.Contains("furmark") || text.Contains("sensor") || text.Contains("speccy") || text.Contains("coretemp"))
                return "Diagnóstico";

            // Redes y Control Remoto
            if (Regex.IsMatch(text, @"\bnet\b") || Regex.IsMatch(text, @"\bip\b") || text.Contains("anydesk") || text.Contains("teamview") ||
                text.Contains("rustdesk") || text.Contains("wifi") || text.Contains("ping") || text.Contains("wireshark") ||
                text.Contains("putty") || text.Contains("ftp") || text.Contains("ssh") || text.Contains("vpn") || text.Contains("lan"))
                return "Redes";

            // Limpieza
            if (text.Contains("clean") || text.Contains("trash") || text.Contains("bleach") || text.Contains("temp") ||
                text.Contains("ccleaner") || text.Contains("junk") || text.Contains("unins") || text.Contains("dism++") ||
                text.Contains("geek") || text.Contains("revo"))
                return "Limpieza";

            // Seguridad
            if (text.Contains("antivirus") || text.Contains("security") || text.Contains("defender") || text.Contains("lock") ||
                text.Contains("kaspersky") || text.Contains("malware") || text.Contains("adwclean") || text.Contains("bitlocker") ||
                text.Contains("firewall") || text.Contains("cert"))
                return "Seguridad";

            // Hardware
            if (text.Contains("ddu") || text.Contains("display driver") || text.Contains("hardware") || text.Contains("rufus") ||
                text.Contains("ventoy") || text.Contains("etcher") || text.Contains("format") || text.Contains("partition") ||
                text.Contains("disk") || text.Contains("ssd") || text.Contains("flash"))
                return "Hardware";

            // Desarrollo
            if (text.Contains("code") || text.Contains("git") || text.Contains("vscode") || text.Contains("python") ||
                text.Contains("node") || text.Contains("sublime") || text.Contains("develop") || text.Contains("compiler"))
                return "Desarrollo";

            // Ofimática
            if (text.Contains("office") || text.Contains("pdf") || text.Contains("reader") || text.Contains("word") ||
                text.Contains("excel") || text.Contains("note") || text.Contains("notep") || text.Contains("writer"))
                return "Ofimática";

            // Mantenimiento
            if (text.Contains("manten") || text.Contains("debloat") || text.Contains("titus") || text.Contains("sfc") ||
                text.Contains("repair") || text.Contains("tweak") || text.Contains("optimizer") || text.Contains("wmt") ||
                text.Contains("windows-maintenance") || text.Contains("sysinternals") || text.Contains("autorun") ||
                text.Contains("processhacker") || text.Contains("procexp"))
                return "Mantenimiento";

            // Sistemas Operativos e Instaladores ISO
            if (text.Contains("windows") || text.Contains("win10") || text.Contains("win11") || text.Contains("win7") ||
                text.Contains("ubuntu") || text.Contains("linux") || text.Contains("server") || text.Contains("debian") ||
                text.Contains("fedora") || text.Contains("hiren") || text.Contains("winpe") || text.Contains("strelec"))
                return "Sistemas Operativos";

            if (text.Contains("setup") || text.Contains("install") || 
                cmd.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || cmd.EndsWith(".img", StringComparison.OrdinalIgnoreCase) || 
                text.Contains(".iso") || text.Contains(".img"))
                return "Instaladores";

            return "General";
        }
    }
}
