using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NexusTools.Models;

namespace NexusTools.Services
{
    /// <summary>
    /// Servicio encargado de sanitizar, deduplicar, reconciliar rutas rotas y validar
    /// la arquitectura de las herramientas del catálogo local.
    /// </summary>
    public static class ToolCatalogSanitizerService
    {
        /// <summary>
        /// Carpetas de suites complejas que contienen múltiples sub-ejecutables internos
        /// y no deben registrarse como categorías ni herramientas individuales salvo su lanzador principal.
        /// </summary>
        public static readonly IReadOnlyList<string> KnownSuiteFolderNames = new[]
        {
            "KX_Universal_Printer_Driver",
            "KXUniversal_Printer_Driver",
            "Snappy Driver R2408",
            "Windows-Maintenance-Tool-main",
            "Office"
        };

        /// <summary>
        /// Ejecuta el pipeline completo de limpieza, reparación y organización del catálogo de herramientas.
        /// Retorna la lista limpia y un booleano indicando si hubo cambios que requieren persistencia.
        /// </summary>
        public static (List<ToolItem> CleanedTools, bool WasUpdated) SanitizeAndReconcile(List<ToolItem> tools)
        {
            if (tools == null) return (new List<ToolItem>(), false);

            bool updated = false;

            // 1. Reparación automática de emparejamiento Dual indebido
            if (RepairDualArchitecturePairings(tools))
            {
                updated = true;
            }

            // 2. Limpieza de duplicados generados por escaneos previos
            var (deduped, dedupUpdated) = DeduplicateTools(tools);
            if (dedupUpdated) updated = true;

            // 3. Filtrado de herramientas internas de suites conocidas
            var (filteredSuites, suiteUpdated) = FilterInternalSuiteSubFiles(deduped);
            if (suiteUpdated) updated = true;

            // 4. Reconciliación de rutas rotas con instaladores/ejecutables gemelos válidos en disco
            if (ReconcileBrokenPathsWithValidTwins(filteredSuites))
            {
                updated = true;
            }

            // 5. Verificación y asignación de arquitectura PE
            if (EnsureValidArchitectures(filteredSuites))
            {
                updated = true;
            }

            // 6. Organización automática de archivos sueltos en subcarpetas por categoría
            if (ConfigService.OrganizeToolsIntoCategoryFolders(filteredSuites))
            {
                updated = true;
            }

            return (filteredSuites, updated);
        }

        private static bool RepairDualArchitecturePairings(List<ToolItem> tools)
        {
            bool updated = false;
            string baseDir = PortableManager.BaseDirectory;
            string portableRoot = ConfigService.PortableAppsDir.TrimEnd('\\', '/');

            foreach (var tool in tools)
            {
                if (!string.IsNullOrWhiteSpace(tool.Command32))
                {
                    if (tool.Command.Contains("HP Support Assistant", StringComparison.OrdinalIgnoreCase) &&
                        !tool.Name.Contains("Support Assistant", StringComparison.OrdinalIgnoreCase))
                    {
                        tool.Command = tool.Command32;
                        tool.Command32 = null;
                        tool.Architecture = BinaryArchitectureHelper.DetectArchitecture(tool.Command);
                        updated = true;
                    }
                    else
                    {
                        string full1 = Path.IsPathRooted(tool.Command) ? tool.Command : Path.Combine(baseDir, tool.Command);
                        string full2 = Path.IsPathRooted(tool.Command32) ? tool.Command32 : Path.Combine(baseDir, tool.Command32);
                        string? dir1 = Path.GetDirectoryName(full1);
                        string? dir2 = Path.GetDirectoryName(full2);

                        bool inRoot = dir1 != null && dir1.TrimEnd('\\', '/').Equals(portableRoot, StringComparison.OrdinalIgnoreCase);

                        if (inRoot ||
                            !string.Equals(dir1, dir2, StringComparison.OrdinalIgnoreCase) ||
                            !BinaryArchitectureHelper.AreCompanionExecutables(full1, full2))
                        {
                            tool.Command32 = null;
                            tool.Architecture = BinaryArchitectureHelper.DetectArchitecture(tool.Command);
                            updated = true;
                        }
                    }
                }
                else if (string.Equals(tool.Architecture, "Dual", StringComparison.OrdinalIgnoreCase) &&
                         string.IsNullOrWhiteSpace(tool.Command32))
                {
                    tool.Architecture = BinaryArchitectureHelper.DetectArchitecture(tool.Command);
                    updated = true;
                }
            }

            return updated;
        }

        private static (List<ToolItem> Cleaned, bool Updated) DeduplicateTools(List<ToolItem> tools)
        {
            bool updated = false;
            var cleanedList = new List<ToolItem>(tools.Count);
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Priorizar herramientas personalizadas sobre las marcadas como "Detectado automáticamente"
            var orderedTools = tools
                .OrderBy(t => t.Description?.StartsWith("Detectado automáticamente", StringComparison.OrdinalIgnoreCase) == true ? 1 : 0)
                .ToList();

            foreach (var tool in orderedTools)
            {
                if (string.IsNullOrWhiteSpace(tool.Command))
                {
                    updated = true;
                    continue;
                }

                string norm = PortableManager.GetRelativePath(tool.Command).Trim().Replace('/', '\\');
                string fileOrFolder = Path.GetFileName(norm);

                if (!seenPaths.Contains(norm) && !seenPaths.Contains(fileOrFolder))
                {
                    seenPaths.Add(norm);
                    if (!string.IsNullOrWhiteSpace(fileOrFolder))
                    {
                        seenPaths.Add(fileOrFolder);
                    }

                    if (!string.IsNullOrWhiteSpace(tool.Command32))
                    {
                        string norm32 = PortableManager.GetRelativePath(tool.Command32).Trim().Replace('/', '\\');
                        seenPaths.Add(norm32);
                        string file32 = Path.GetFileName(norm32);
                        if (!string.IsNullOrWhiteSpace(file32))
                        {
                            seenPaths.Add(file32);
                        }
                    }

                    cleanedList.Add(tool);
                }
                else
                {
                    updated = true;
                }
            }

            return (cleanedList, updated);
        }

        private static (List<ToolItem> LegitimateTools, bool Updated) FilterInternalSuiteSubFiles(List<ToolItem> tools)
        {
            bool updated = false;
            var legitimateTools = new List<ToolItem>(tools.Count);

            foreach (var tool in tools)
            {
                bool hasSuiteCategory = KnownSuiteFolderNames.Any(s => string.Equals(tool.Category, s, StringComparison.OrdinalIgnoreCase));
                bool isInternalSubFile = false;

                string norm = (tool.Command ?? "").Replace('/', '\\');
                foreach (var suiteName in KnownSuiteFolderNames)
                {
                    string suitePrefix = $"PortableApps\\{suiteName}\\";
                    if (norm.StartsWith(suitePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        string fn = Path.GetFileName(norm);
                        bool isMainLauncher = fn.Equals("KmInst64.exe", StringComparison.OrdinalIgnoreCase) ||
                                              fn.StartsWith("Snappy Driver_x", StringComparison.OrdinalIgnoreCase) ||
                                              fn.Equals("Start_WMT_GUI.bat", StringComparison.OrdinalIgnoreCase) ||
                                              fn.EndsWith(".img", StringComparison.OrdinalIgnoreCase) ||
                                              fn.EndsWith(".iso", StringComparison.OrdinalIgnoreCase);

                        if (!isMainLauncher)
                        {
                            isInternalSubFile = true;
                            break;
                        }
                    }
                }

                if (hasSuiteCategory || isInternalSubFile)
                {
                    updated = true;
                    continue;
                }

                legitimateTools.Add(tool);
            }

            return (legitimateTools, updated);
        }

        private static bool ReconcileBrokenPathsWithValidTwins(List<ToolItem> tools)
        {
            bool updated = false;
            string baseDir = PortableManager.BaseDirectory;

            for (int i = tools.Count - 1; i >= 0; i--)
            {
                var tool = tools[i];
                if (tool.IsWebCommand) continue;

                string fullPath = Path.IsPathRooted(tool.Command) ? tool.Command : Path.Combine(baseDir, tool.Command);
                if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
                {
                    string canon = VersionService.CanonicalizeName(tool.Name);

                    var validTwin = tools.FirstOrDefault(other => other != tool &&
                        (string.Equals(other.Name, tool.Name, StringComparison.OrdinalIgnoreCase) ||
                         (canon.Length >= 3 && (VersionService.CanonicalizeName(other.Name).Equals(canon, StringComparison.OrdinalIgnoreCase) ||
                                                VersionService.CanonicalizeName(Path.GetFileName(other.Command)).Equals(canon, StringComparison.OrdinalIgnoreCase)))) &&
                        File.Exists(Path.IsPathRooted(other.Command) ? other.Command : Path.Combine(baseDir, other.Command)));

                    if (validTwin != null)
                    {
                        if (validTwin.Name.Length > 20 ||
                            validTwin.Name.Contains("msi", StringComparison.OrdinalIgnoreCase) ||
                            validTwin.Description?.StartsWith("Detectado automáticamente", StringComparison.OrdinalIgnoreCase) == true)
                        {
                            validTwin.Name = tool.Name;
                            if (!string.IsNullOrWhiteSpace(tool.Description))
                            {
                                validTwin.Description = tool.Description;
                            }
                        }

                        tools.RemoveAt(i);
                        updated = true;
                    }
                }
            }

            return updated;
        }

        private static bool EnsureValidArchitectures(List<ToolItem> tools)
        {
            bool updated = false;

            foreach (var tool in tools)
            {
                if (string.IsNullOrWhiteSpace(tool.Architecture))
                {
                    var (p64, p32) = BinaryArchitectureHelper.FindDualArchitecturePair(tool.Command);
                    if (p64 != null && p32 != null)
                    {
                        tool.Architecture = "Dual";
                        tool.Command = p64;
                        tool.Command32 = p32;
                    }
                    else
                    {
                        tool.Architecture = BinaryArchitectureHelper.DetectArchitecture(tool.Command);
                    }
                    updated = true;
                }
            }

            return updated;
        }
    }
}

