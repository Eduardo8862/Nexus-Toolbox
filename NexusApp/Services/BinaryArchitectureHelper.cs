using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;

namespace NexusTools.Services
{
    public static class BinaryArchitectureHelper
    {
        private static readonly ConcurrentDictionary<string, (DateTime LastWrite, long Length, string Arch)> _cache =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Detecta la arquitectura del ejecutable inspeccionando su cabecera PE nativa de Windows (MZ/PE header).
        /// Devuelve "x64", "x86", "ARM64" o "Universal" (para scripts web/powershell).
        /// </summary>
        public static string? DetectArchitecture(string commandOrPath)
        {
            if (string.IsNullOrWhiteSpace(commandOrPath)) return null;

            // 1. Scripts universales y One-Liners
            if (commandOrPath.Contains("irm ", StringComparison.OrdinalIgnoreCase) ||
                commandOrPath.Contains("iex ", StringComparison.OrdinalIgnoreCase) ||
                commandOrPath.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
                commandOrPath.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ||
                commandOrPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                commandOrPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
            {
                return "Universal";
            }

            // 2. Imágenes de disco ISO e IMG
            if (commandOrPath.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || commandOrPath.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
            {
                string lower = commandOrPath.ToLowerInvariant();
                if (lower.Contains("x64") || lower.Contains("64bit") || lower.Contains("amd64"))
                    return "ISO (x64)";
                if (lower.Contains("x86") || lower.Contains("32bit") || lower.Contains("x32"))
                    return "ISO (x86)";
                return "ISO";
            }

            string baseDir = PortableManager.BaseDirectory;
            string resolved = Path.IsPathRooted(commandOrPath) ? commandOrPath : Path.Combine(baseDir, commandOrPath);

            // Si es una carpeta, buscar el ejecutable principal en ella
            if (Directory.Exists(resolved))
            {
                string root = Path.GetPathRoot(resolved) ?? "";
                if (resolved.TrimEnd('\\', '/').Equals(root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                    resolved.TrimEnd('\\', '/').Equals(baseDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                    resolved.TrimEnd('\\', '/').Equals(ConfigService.PortableAppsDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                string? mainExe = ProcessRunner.FindExecutableInFolder(resolved);
                if (mainExe != null) resolved = mainExe;
                else return null;
            }

            if (!File.Exists(resolved)) return null;

            try
            {
                var fileInfo = new FileInfo(resolved);
                DateTime lastWrite = fileInfo.LastWriteTimeUtc;
                long length = fileInfo.Length;

                if (_cache.TryGetValue(resolved, out var cached) &&
                    cached.LastWrite == lastWrite &&
                    cached.Length == length)
                {
                    return cached.Arch;
                }

                string? arch = ReadPeArchitecture(resolved);
                if (!string.IsNullOrEmpty(arch))
                {
                    _cache[resolved] = (lastWrite, length, arch);
                }
                return arch;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Lee los primeros bytes de la cabecera PE para determinar el Machine Type exacto.
        /// </summary>
        private static string? ReadPeArchitecture(string filePath)
        {
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length < 64) return null;

                using var reader = new BinaryReader(fs);

                // Firma DOS ("MZ" = 0x5A4D)
                ushort dosSig = reader.ReadUInt16();
                if (dosSig != 0x5A4D) return null;

                // Desplazamiento a la cabecera PE (offset 0x3C)
                fs.Seek(0x3C, SeekOrigin.Begin);
                int peOffset = reader.ReadInt32();
                if (peOffset <= 0 || peOffset > fs.Length - 24) return null;

                // Firma PE ("PE\0\0" = 0x00004550)
                fs.Seek(peOffset, SeekOrigin.Begin);
                uint peSig = reader.ReadUInt32();
                if (peSig != 0x00004550) return null;

                // Machine Type (offset peOffset + 4)
                ushort machine = reader.ReadUInt16();

                return machine switch
                {
                    0x8664 => "x64",   // IMAGE_FILE_MACHINE_AMD64 (Windows 64-bit)
                    0x014c => "x86",   // IMAGE_FILE_MACHINE_I386 (Windows 32-bit)
                    0xAA64 => "ARM64", // IMAGE_FILE_MACHINE_ARM64
                    _ => "x86"
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Busca si en la misma carpeta existe un ejecutable compañero (uno x64 y otro x86).
        /// Si lo encuentra, devuelve la ruta del ejecutable de 64 bits y el de 32 bits.
        /// </summary>
        public static (string? Exe64, string? Exe32) FindDualArchitecturePair(string currentExeOrFolderPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(currentExeOrFolderPath)) return (null, null);

                string baseDir = PortableManager.BaseDirectory;
                string resolved = Path.IsPathRooted(currentExeOrFolderPath) ? currentExeOrFolderPath : Path.Combine(baseDir, currentExeOrFolderPath);
                string? folder = Directory.Exists(resolved) ? resolved : Path.GetDirectoryName(resolved);

                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    return (null, null);

                // SEGURIDAD ESTRICTA: NUNCA buscar en la raíz de una unidad (F:\, C:\) ni en la raíz de la app
                string root = Path.GetPathRoot(folder) ?? "";
                if (folder.TrimEnd('\\', '/').Equals(root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                    folder.TrimEnd('\\', '/').Equals(baseDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                {
                    return (null, null);
                }

                // Si la carpeta es directamente PortableApps (la raíz del contenedor de apps),
                // NUNCA emparejar ejecutables sueltos entre sí ya que son programas distintos.
                bool isPortableAppsRoot = folder.TrimEnd('\\', '/').Equals(ConfigService.PortableAppsDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
                if (isPortableAppsRoot)
                {
                    return (null, null);
                }

                var exes = Directory.GetFiles(folder, "*.exe", SearchOption.TopDirectoryOnly);
                if (exes.Length < 2)
                {
                    exes = Directory.GetFiles(folder, "*.exe", SearchOption.AllDirectories);
                }

                if (exes.Length < 2) return (null, null);

                string? exe64 = null;
                string? exe32 = null;

                // Si se especificó un archivo concreto como punto de partida
                if (File.Exists(resolved))
                {
                    string? baseArch = DetectArchitecture(resolved);
                    if (baseArch == "x64") exe64 = resolved;
                    else if (baseArch == "x86") exe32 = resolved;
                }

                // Filtrar ejecutables candidatos (descartar desinstaladores, etc.)
                var candidates = exes.Where(exe =>
                {
                    string n = Path.GetFileName(exe).ToLowerInvariant();
                    return !n.Contains("unins") && !n.Contains("setup") && !n.Contains("update") && !n.Contains("crash");
                }).ToList();

                if (candidates.Count == 0) candidates = exes.ToList();

                // Buscar la contraparte que sea genuinamente el mismo programa
                foreach (var exe in candidates)
                {
                    if (string.Equals(exe, resolved, StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Si partimos de un archivo concreto, exigir que sean variantes del mismo software
                    if (File.Exists(resolved) && !AreCompanionExecutables(resolved, exe))
                        continue;

                    string? arch = DetectArchitecture(exe);
                    if (arch == "x64" && exe64 == null)
                    {
                        exe64 = exe;
                    }
                    else if (arch == "x86" && exe32 == null)
                    {
                        exe32 = exe;
                    }

                    if (exe64 != null && exe32 != null) break;
                }

                // Validar que ambos ejecutables sean variantes compañeras de la misma aplicación
                if (exe64 != null && exe32 != null && AreCompanionExecutables(exe64, exe32))
                {
                    return (PortableManager.GetRelativePath(exe64), PortableManager.GetRelativePath(exe32));
                }
            }
            catch { }

            return (null, null);
        }

        public static bool AreCompanionExecutables(string path1, string path2)
        {
            string name1 = Path.GetFileNameWithoutExtension(path1).ToLowerInvariant();
            string name2 = Path.GetFileNameWithoutExtension(path2).ToLowerInvariant();

            if (name1 == name2) return false;

            string norm1 = NormalizeExeName(name1);
            string norm2 = NormalizeExeName(name2);

            if (norm1 == norm2 && !string.IsNullOrWhiteSpace(norm1))
                return true;

            bool has64_1 = Has64Indicator(name1);
            bool has64_2 = Has64Indicator(name2);

            if (has64_1 != has64_2)
            {
                if (norm1.StartsWith(norm2, StringComparison.OrdinalIgnoreCase) ||
                    norm2.StartsWith(norm1, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string NormalizeExeName(string name)
        {
            return name.Replace("_x64", "")
                       .Replace("-x64", "")
                       .Replace(".x64", "")
                       .Replace("x64", "")
                       .Replace("_64bit", "")
                       .Replace("64bit", "")
                       .Replace("_64", "")
                       .Replace("_x86", "")
                       .Replace("-x86", "")
                       .Replace(".x86", "")
                       .Replace("x86", "")
                       .Replace("_x32", "")
                       .Replace("-x32", "")
                       .Replace(".x32", "")
                       .Replace("x32", "")
                       .Replace("_32bit", "")
                       .Replace("32bit", "")
                       .Replace("_32", "")
                       .Replace("_win32", "")
                       .Replace("win32", "")
                       .Replace("_win64", "")
                       .Replace("win64", "")
                       .Replace("_ia32", "")
                       .Replace("ia32", "")
                       .Trim('_', '-', '.', ' ');
        }

        private static bool Has64Indicator(string name)
        {
            return name.Contains("x64") || name.Contains("64") || name.Contains("win64") || name.Contains("amd64");
        }
    }
}
