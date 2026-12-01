using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using NexusTools.Models;

namespace NexusTools.Services
{
    /// <summary>
    /// Gestiona los archivos complementarios (.txt de licencias/seriales/instrucciones) y carpetas auxiliares
    /// (como parches o archivos para impresoras antiguas de Kyocera) asociados a cada herramienta.
    /// Al ejecutar la herramienta, abre automáticamente estos recursos y los trae al frente (primer plano).
    /// </summary>
    public static class CompanionService
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        private const int SW_RESTORE = 9;

        /// <summary>
        /// Resuelve una ruta relativa o absoluta respecto al directorio base de NexusToolbox.
        /// </summary>
        public static string? ResolveFullPath(string? relativeOrAbsolute)
        {
            if (string.IsNullOrWhiteSpace(relativeOrAbsolute)) return null;
            string clean = relativeOrAbsolute.Trim();
            if (clean.Contains('|') || clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return null;
            try
            {
                return Path.IsPathRooted(clean)
                    ? clean
                    : Path.Combine(PortableManager.BaseDirectory, clean);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Obtiene la ruta completa del archivo .txt de licencias/notas asociado a una herramienta,
        /// ya sea configurado explícitamente o auto-detectado junto al ejecutable.
        /// </summary>
        public static string? GetCompanionTextFile(ToolItem tool)
        {
            if (tool == null) return null;

            // 1. Si el usuario desactivó explícitamente el archivo .txt
            if (!string.IsNullOrWhiteSpace(tool.CompanionTxtPath))
            {
                if (tool.CompanionTxtPath.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionTxtPath.Equals("ninguno", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionTxtPath.Equals("desactivado", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionTxtPath.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string? full = ResolveFullPath(tool.CompanionTxtPath);
                if (full != null && File.Exists(full))
                    return full;
            }

            // 2. Si CompanionFolderPath apunta por error a un archivo .txt
            if (!string.IsNullOrWhiteSpace(tool.CompanionFolderPath))
            {
                if (!tool.CompanionFolderPath.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionFolderPath.Equals("ninguno", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionFolderPath.Equals("desactivado", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionFolderPath.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                {
                    string? full = ResolveFullPath(tool.CompanionFolderPath);
                    if (full != null && File.Exists(full) && full.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
                        return full;
                }
            }

            if (tool.IsWebCommand || tool.IsIso) return null;

            // 3. Auto-detección inteligente en la carpeta de la herramienta
            string? cmdFull = ResolveFullPath(tool.Command);
            if (string.IsNullOrWhiteSpace(cmdFull)) return null;

            string? toolDir = Directory.Exists(cmdFull) ? cmdFull : Path.GetDirectoryName(cmdFull);
            if (string.IsNullOrWhiteSpace(toolDir) || !Directory.Exists(toolDir)) return null;

            try
            {
                string exeBaseName = Path.GetFileNameWithoutExtension(cmdFull).ToLowerInvariant();
                string cleanToolKey = VersionService.CanonicalizeName(tool.Name);
                string cleanFileKey = VersionService.CanonicalizeName(exeBaseName);

                bool isSharedCategoryFolder = IsCategoryOrRootPortableFolder(toolDir);

                var txtFiles = Directory.GetFiles(toolDir, "*.txt", SearchOption.TopDirectoryOnly);
                if (txtFiles.Length == 0 && !isSharedCategoryFolder)
                {
                    txtFiles = Directory.GetFiles(toolDir, "*.txt", SearchOption.AllDirectories);
                }

                if (txtFiles.Length == 0) return null;

                string[] licenseKeywords = { "licencia", "licencias", "license", "serial", "seriales", "key", "keys", "clave", "claves", "activ", "codigo", "notas", "instrucciones" };
                string[] ignoreTxtNames = { "eula", "copying", "thirdparty", "credits", "changelog", "whatsnew", "history" };

                foreach (var txt in txtFiles)
                {
                    string txtName = Path.GetFileNameWithoutExtension(txt).ToLowerInvariant();
                    if (ignoreTxtNames.Any(ig => txtName.Contains(ig))) continue;

                    string txtKey = VersionService.CanonicalizeName(txtName);

                    if (isSharedCategoryFolder)
                    {
                        bool isDriverBooster = tool.Name.Contains("booster", StringComparison.OrdinalIgnoreCase) ||
                                               tool.Command.Contains("booster", StringComparison.OrdinalIgnoreCase);

                        bool matchesTool = (!string.IsNullOrEmpty(cleanToolKey) && cleanToolKey.Length >= 3 && (txtKey.Contains(cleanToolKey) || cleanToolKey.Contains(txtKey))) ||
                                           (!string.IsNullOrEmpty(cleanFileKey) && cleanFileKey.Length >= 3 && (txtKey.Contains(cleanFileKey) || cleanFileKey.Contains(txtKey))) ||
                                           (isDriverBooster && (txtName.Contains("booster") || licenseKeywords.Any(k => txtName.Contains(k)) || txtFiles.Length == 1));

                        if (matchesTool)
                            return txt;
                    }
                    else
                    {
                        // En una carpeta propia dedicada al programa: priorizar archivos de licencia/seriales/notas o del mismo nombre
                        if (licenseKeywords.Any(k => txtName.Contains(k)) ||
                            (!string.IsNullOrEmpty(cleanToolKey) && txtKey.Contains(cleanToolKey)))
                        {
                            return txt;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Obtiene la carpeta complementaria asociada a una herramienta (ej. archivos adicionales de Kyocera).
        /// </summary>
        public static string? GetCompanionFolder(ToolItem tool)
        {
            if (tool == null) return null;

            // 1. Si el usuario desactivó explícitamente la carpeta complementaria
            if (!string.IsNullOrWhiteSpace(tool.CompanionFolderPath))
            {
                if (tool.CompanionFolderPath.Equals("none", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionFolderPath.Equals("ninguno", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionFolderPath.Equals("desactivado", StringComparison.OrdinalIgnoreCase) ||
                    tool.CompanionFolderPath.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string? full = ResolveFullPath(tool.CompanionFolderPath);
                if (full != null && Directory.Exists(full))
                    return full;
            }

            // 2. Si CompanionTxtPath apunta a un directorio
            if (!string.IsNullOrWhiteSpace(tool.CompanionTxtPath))
            {
                if (!tool.CompanionTxtPath.Equals("none", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionTxtPath.Equals("ninguno", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionTxtPath.Equals("desactivado", StringComparison.OrdinalIgnoreCase) &&
                    !tool.CompanionTxtPath.Equals("disabled", StringComparison.OrdinalIgnoreCase))
                {
                    string? full = ResolveFullPath(tool.CompanionTxtPath);
                    if (full != null && Directory.Exists(full))
                        return full;
                }
            }

            if (tool.IsWebCommand || tool.IsIso) return null;

            // 3. Auto-detección para casos conocidos como Kyocera o subcarpetas de parches/archivos extra
            string? cmdFull = ResolveFullPath(tool.Command);
            if (string.IsNullOrWhiteSpace(cmdFull)) return null;

            string? toolDir = Directory.Exists(cmdFull) ? cmdFull : Path.GetDirectoryName(cmdFull);
            if (string.IsNullOrWhiteSpace(toolDir) || !Directory.Exists(toolDir)) return null;

            try
            {
                string combined = (tool.Name + " " + tool.Command).ToLowerInvariant();
                bool isKyocera = combined.Contains("kyocera") || combined.Contains("kx_universal") || combined.Contains("kx universal");

                if (!IsCategoryOrRootPortableFolder(toolDir))
                {
                    var subDirs = Directory.GetDirectories(toolDir, "*", SearchOption.TopDirectoryOnly);
                    string[] folderKeywords = { "archivos", "copiar", "antiguas", "impresora", "patch", "crack", "fix", "extra", "custom", "config", "modelos", "inf", "driver" };

                    foreach (var sub in subDirs)
                    {
                        string subName = new DirectoryInfo(sub).Name.ToLowerInvariant();
                        if (folderKeywords.Any(k => subName.Contains(k)))
                            return sub;
                    }

                    // Si es Kyocera y está en su propia carpeta, abrir la carpeta raíz de Kyocera (o su subcarpeta) para tener a mano los archivos a copiar
                    if (isKyocera)
                    {
                        return toolDir;
                    }
                }
                else if (isKyocera)
                {
                    // Buscar si hay una carpeta de Kyocera dentro de PortableApps o de la categoría actual
                    var candidateDirs = Directory.GetDirectories(toolDir, "*kyocera*", SearchOption.TopDirectoryOnly)
                        .Concat(Directory.GetDirectories(toolDir, "*kx*", SearchOption.TopDirectoryOnly))
                        .Concat(Directory.GetDirectories(PortableManager.PortableDirectory, "*kyocera*", SearchOption.AllDirectories))
                        .ToList();

                    if (candidateDirs.Count > 0)
                        return candidateDirs[0];
                }
            }
            catch { }

            return null;
        }

        private static bool IsCategoryOrRootPortableFolder(string folderPath)
        {
            string norm = folderPath.TrimEnd('\\', '/');
            string portableRoot = PortableManager.PortableDirectory.TrimEnd('\\', '/');
            if (norm.Equals(portableRoot, StringComparison.OrdinalIgnoreCase))
                return true;

            string? parent = Path.GetDirectoryName(norm)?.TrimEnd('\\', '/');
            if (parent != null && parent.Equals(portableRoot, StringComparison.OrdinalIgnoreCase))
            {
                string dirName = new DirectoryInfo(norm).Name;
                string[] standardCategories =
                {
                    "Drivers", "Hardware", "Redes", "Seguridad", "Limpieza", "Mantenimiento",
                    "Navegadores", "Multimedia", "Desarrollo", "Diagnóstico", "Diagnostico",
                    "Ofimática", "Ofimatica", "Activadores", "Instaladores", "General", "Utilidades"
                };
                if (standardCategories.Any(c => c.Equals(dirName, StringComparison.OrdinalIgnoreCase)))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Crea o devuelve la ruta por defecto para el archivo .txt de licencias/notas de una herramienta.
        /// </summary>
        public static string GetOrCreateDefaultTxtPath(ToolItem tool)
        {
            string? existing = GetCompanionTextFile(tool);
            if (!string.IsNullOrWhiteSpace(existing) && File.Exists(existing))
                return existing;

            string? cmdFull = ResolveFullPath(tool.Command);
            string targetDir = (!string.IsNullOrWhiteSpace(cmdFull) && Path.GetDirectoryName(cmdFull) is string d && Directory.Exists(d))
                ? d
                : PortableManager.GetCategoryDirectory(tool.Category);

            string safeName = string.Join("_", tool.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries)).Trim();
            if (string.IsNullOrWhiteSpace(safeName)) safeName = "herramienta";

            string txtPath = Path.Combine(targetDir, $"{safeName}_licencias.txt");
            if (!File.Exists(txtPath))
            {
                try
                {
                    File.WriteAllText(txtPath, $"=== {tool.Name} — Licencias / Notas ==={Environment.NewLine}", System.Text.Encoding.UTF8);
                }
                catch { }
            }

            tool.CompanionTxtPath = PortableManager.GetRelativePath(txtPath);
            return txtPath;
        }

        /// <summary>
        /// Ejecuta y trae al frente el archivo .txt de licencias y/o la carpeta complementaria después de iniciar la herramienta.
        /// </summary>
        public static void LaunchCompanionsAndBringToFront(ToolItem tool)
        {
            if (tool == null) return;

            string? txtFile = GetCompanionTextFile(tool);
            string? folder = GetCompanionFolder(tool);

            if (string.IsNullOrWhiteSpace(txtFile) && string.IsNullOrWhiteSpace(folder))
                return;

            _ = Task.Run(async () =>
            {
                try
                {
                    // Esperar brevemente para que el instalador/programa principal abra su ventana primero
                    // y nuestros recursos complementarios queden encima (en primer plano).
                    await Task.Delay(750);

                    if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                    {
                        var expPsi = new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"\"{folder}\"",
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Normal
                        };
                        Process.Start(expPsi);
                        await Task.Delay(350);
                    }

                    if (!string.IsNullOrWhiteSpace(txtFile) && File.Exists(txtFile))
                    {
                        var notePsi = new ProcessStartInfo
                        {
                            FileName = "notepad.exe",
                            Arguments = $"\"{txtFile}\"",
                            UseShellExecute = true,
                            WindowStyle = ProcessWindowStyle.Normal
                        };
                        var proc = Process.Start(notePsi);
                        if (proc != null)
                        {
                            for (int i = 0; i < 15; i++)
                            {
                                await Task.Delay(150);
                                proc.Refresh();
                                if (proc.MainWindowHandle != IntPtr.Zero)
                                {
                                    ShowWindow(proc.MainWindowHandle, SW_RESTORE);
                                    BringWindowToTop(proc.MainWindowHandle);
                                    SetForegroundWindow(proc.MainWindowHandle);
                                    break;
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CompanionService] Error abriendo complementos: {ex.Message}");
                }
            });
        }
    }
}
