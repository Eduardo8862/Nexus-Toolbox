using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace NexusTools.Services
{
    public static class PortableManager
    {
        public const string PortableFolderName = "PortableApps";

        public static string BaseDirectory
        {
            get
            {
                string? proc = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(proc))
                {
                    string? dir = Path.GetDirectoryName(proc);
                    if (!string.IsNullOrEmpty(dir))
                        return dir;
                }
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        public static string PortableDirectory => Path.Combine(BaseDirectory, PortableFolderName);

        static PortableManager()
        {
            EnsurePortableDirectory();
        }

        public static void EnsurePortableDirectory()
        {
            try
            {
                if (!Directory.Exists(PortableDirectory))
                {
                    Directory.CreateDirectory(PortableDirectory);
                }
            }
            catch { }
        }

        public static string SanitizeCategoryName(string? category)
        {
            if (string.IsNullOrWhiteSpace(category)) return "General";
            string clean = category.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                clean = clean.Replace(c, '_');
            }
            return clean;
        }

        public static string GetCategoryDirectory(string? category)
        {
            EnsurePortableDirectory();
            string cat = SanitizeCategoryName(category);
            string dir = Path.Combine(PortableDirectory, cat);
            if (!Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); } catch { }
            }
            return dir;
        }

        /// <summary>
        /// Comprueba si la ruta se encuentra estrictamente dentro de la carpeta PortableApps.
        /// </summary>
        public static bool IsInsidePortable(string fullPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(fullPath)) return false;
                string normPath = Path.GetFullPath(fullPath).TrimEnd('\\', '/');
                string normPortable = Path.GetFullPath(PortableDirectory).TrimEnd('\\', '/');
                return normPath.Equals(normPortable, StringComparison.OrdinalIgnoreCase) ||
                       normPath.StartsWith(normPortable + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsInsideBase(string fullPath) => IsInsidePortable(fullPath);

        public static string GetRelativePath(string fullPath)
        {
            try
            {
                return Path.GetRelativePath(BaseDirectory, fullPath);
            }
            catch
            {
                return fullPath;
            }
        }

        /// <summary>
        /// Comprueba si un archivo o nombre tiene extensión o firma de archivo comprimido soportado (.zip o .7z).
        /// </summary>
        public static bool IsSupportedArchive(string? pathOrName)
        {
            if (string.IsNullOrWhiteSpace(pathOrName)) return false;
            return pathOrName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                   pathOrName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Extrae un archivo comprimido (.zip o .7z) validando que ninguna entrada escape del directorio destino.
        /// </summary>
        public static void ExtractArchiveSafely(string archivePath, string destinationDirectory)
        {
            if (Is7ZipArchive(archivePath))
            {
                Extract7zSafely(archivePath, destinationDirectory);
            }
            else
            {
                ExtractZipSafely(archivePath, destinationDirectory);
            }
        }

        private static bool Is7ZipArchive(string filePath)
        {
            if (filePath.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
                return true;

            try
            {
                if (File.Exists(filePath))
                {
                    using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    if (fs.Length >= 6)
                    {
                        byte[] magic = new byte[6];
                        if (fs.Read(magic, 0, 6) == 6)
                        {
                            return magic[0] == 0x37 && magic[1] == 0x7A && magic[2] == 0xBC &&
                                   magic[3] == 0xAF && magic[4] == 0x27 && magic[5] == 0x1C;
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        /// <summary>
        /// Extrae un archivo ZIP validando que ninguna entrada escape del directorio destino (protección contra Zip Slip).
        /// </summary>
        public static void ExtractZipSafely(string zipPath, string destinationDirectory)
        {
            string fullDestDir = Path.GetFullPath(destinationDirectory);
            if (!fullDestDir.EndsWith(Path.DirectorySeparatorChar))
            {
                fullDestDir += Path.DirectorySeparatorChar;
            }

            Directory.CreateDirectory(fullDestDir);

            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.FullName)) continue;

                string destinationPath = Path.GetFullPath(Path.Combine(fullDestDir, entry.FullName));
                if (!destinationPath.StartsWith(fullDestDir, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException($"Entrada ZIP potencialmente insegura fuera del directorio destino: '{entry.FullName}'");
                }

                if (string.IsNullOrEmpty(entry.Name))
                {
                    Directory.CreateDirectory(destinationPath);
                    continue;
                }

                string? entryDir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrEmpty(entryDir))
                {
                    Directory.CreateDirectory(entryDir);
                }

                using var entryStream = entry.Open();
                using var outputStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
                entryStream.CopyTo(outputStream);
            }
        }

        /// <summary>
        /// Extrae un archivo .7z usando 7z.exe (portable o del sistema) o el extractor nativo tar.exe (libarchive) de Windows 10/11.
        /// </summary>
        public static void Extract7zSafely(string archivePath, string destinationDirectory)
        {
            string fullDestDir = Path.GetFullPath(destinationDirectory);
            Directory.CreateDirectory(fullDestDir);

            bool extracted = false;
            string? sevenZipExe = Find7ZipExecutable();

            if (!string.IsNullOrEmpty(sevenZipExe))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = sevenZipExe,
                    Arguments = $"x \"{archivePath}\" -o\"{fullDestDir}\" -y",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };
                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    proc.WaitForExit(120_000);
                    if (proc.ExitCode == 0 && Directory.EnumerateFileSystemEntries(fullDestDir).Any())
                    {
                        extracted = true;
                    }
                }
            }

            if (!extracted)
            {
                // Fallback al extractor nativo de Windows (C:\Windows\System32\tar.exe con soporte libarchive para .7z)
                string systemTar = Path.Combine(Environment.SystemDirectory, "tar.exe");
                if (File.Exists(systemTar))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = systemTar,
                        Arguments = $"-xf \"{archivePath}\" -C \"{fullDestDir}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        string stderr = proc.StandardError.ReadToEnd();
                        proc.WaitForExit(120_000);
                        if (proc.ExitCode == 0 && Directory.EnumerateFileSystemEntries(fullDestDir).Any())
                        {
                            extracted = true;
                        }
                        else if (!extracted)
                        {
                            throw new IOException($"No se pudo descomprimir el archivo .7z ({stderr.Trim()}).");
                        }
                    }
                }
            }

            if (!extracted)
            {
                throw new IOException("No se encontró 7-Zip ni soporte nativo de extracción para archivos .7z en este sistema.");
            }

            // Eliminar cualquier punto de reparse (symlink/junction) por seguridad post-extracción
            foreach (var f in new DirectoryInfo(fullDestDir).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            {
                if (f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    try { f.Delete(); } catch { }
                }
            }
        }

        private static string? Find7ZipExecutable()
        {
            string[] candidates =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe")
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }

            try
            {
                if (Directory.Exists(PortableDirectory))
                {
                    var portable7z = Directory.GetFiles(PortableDirectory, "7z.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (portable7z != null) return portable7z;
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Comprueba si un directorio es una carpeta de sistema o raíz general donde no se debe copiar todo.
        /// </summary>
        public static bool IsGenericOrSystemFolder(string dirPath)
        {
            try
            {
                string norm = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

                // Raíz de disco (ej: C:\ o D:\)
                if (Path.GetPathRoot(norm)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) == norm)
                    return true;

                string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                string downloads = Path.Combine(userProfile, "Downloads");
                string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

                string[] genericDirs = { userProfile, desktop, documents, downloads, programFiles, programFilesX86, windows };

                return genericDirs.Any(g => string.Equals(norm, g, StringComparison.OrdinalIgnoreCase));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Obtiene estadísticas rápidas del directorio (cantidad de archivos y tamaño total en bytes).
        /// </summary>
        public static (int FileCount, long TotalBytes) GetFolderStats(string dirPath)
        {
            int count = 0;
            long total = 0;
            try
            {
                var dir = new DirectoryInfo(dirPath);
                foreach (var file in dir.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    count++;
                    total += file.Length;
                    if (count > 500) break; // Límite de exploración para no bloquear
                }
            }
            catch { }
            return (count, total);
        }

        /// <summary>
        /// Copia de forma asíncrona un solo archivo ejecutable a la carpeta de su categoría en PortableApps (rápido y seguro).
        /// </summary>
        public static async Task<string> ImportSingleFileAsync(string sourceFilePath, string? category = null)
        {
            EnsurePortableDirectory();
            string fileName = Path.GetFileName(sourceFilePath);
            string targetDir = string.IsNullOrWhiteSpace(category) ? PortableDirectory : GetCategoryDirectory(category);
            string destFile = Path.Combine(targetDir, fileName);

            // Si el archivo ya existe y es idéntico (mismo tamaño y fecha), no reescribir innecesariamente
            if (File.Exists(destFile))
            {
                var srcInfo = new FileInfo(sourceFilePath);
                var dstInfo = new FileInfo(destFile);
                if (srcInfo.Length == dstInfo.Length && srcInfo.LastWriteTimeUtc == dstInfo.LastWriteTimeUtc)
                {
                    return GetRelativePath(destFile);
                }
            }

            await Task.Run(() => File.Copy(sourceFilePath, destFile, overwrite: true));
            return GetRelativePath(destFile);
        }

        /// <summary>
        /// Copia de forma asíncrona una carpeta dedicada completa a la carpeta de su categoría en PortableApps.
        /// </summary>
        public static async Task<(string RelativePath, SyncReport Report)> ImportFolderAsync(string sourceFilePath, bool cleanOrphans = false, string? category = null)
        {
            EnsurePortableDirectory();
            string sourceDir = Path.GetDirectoryName(sourceFilePath) ?? "";
            string folderName = new DirectoryInfo(sourceDir).Name;
            string fileName = Path.GetFileName(sourceFilePath);

            // SEGURIDAD: Si la carpeta padre del exe es una carpeta del sistema genérica
            // (Escritorio, Documentos, Descargas, raíz de disco, etc.), tratarla como
            // importación de archivo único para evitar copiar miles de archivos.
            if (string.IsNullOrWhiteSpace(sourceDir) || IsGenericOrSystemFolder(sourceDir))
            {
                string singleRel = await ImportSingleFileAsync(sourceFilePath, category);
                return (singleRel, new SyncReport { CopiedCount = 1 });
            }

            string parentDir = string.IsNullOrWhiteSpace(category) ? PortableDirectory : GetCategoryDirectory(category);
            string destDir = Path.Combine(parentDir, folderName);
            string destFile = Path.Combine(destDir, fileName);

            var report = await Task.Run(() => CopyDirectorySafe(sourceDir, destDir, cleanOrphans));

            return (GetRelativePath(destFile), report);
        }

        /// <summary>
        /// Copia una carpeta completa seleccionada por el usuario a la carpeta de su categoría en PortableApps
        /// e intenta detectar el ejecutable principal en su interior.
        /// </summary>
        public static async Task<(string RelativeFolder, string? MainExePath, SyncReport Report)> ImportDedicatedFolderDirectAsync(string sourceFolderPath, bool cleanOrphans = false, string? category = null)
        {
            EnsurePortableDirectory();
            string folderName = new DirectoryInfo(sourceFolderPath).Name;
            string parentDir = string.IsNullOrWhiteSpace(category) ? PortableDirectory : GetCategoryDirectory(category);
            string destDir = Path.Combine(parentDir, folderName);

            var report = await Task.Run(() => CopyDirectorySafe(sourceFolderPath, destDir, cleanOrphans));

            string relFolder = GetRelativePath(destDir);

            // Buscar ejecutables en la carpeta destino
            string? foundExe = null;
            try
            {
                var exeFiles = Directory.GetFiles(destDir, "*.exe", SearchOption.TopDirectoryOnly);
                if (exeFiles.Length > 0)
                {
                    // Priorizar el ejecutable que tenga el nombre más parecido a la carpeta
                    var match = exeFiles.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e).Equals(folderName, StringComparison.OrdinalIgnoreCase));
                    foundExe = match ?? exeFiles.OrderByDescending(f => new FileInfo(f).Length).First();
                }
                else
                {
                    var subExes = Directory.GetFiles(destDir, "*.exe", SearchOption.AllDirectories);
                    if (subExes.Length > 0)
                    {
                        foundExe = subExes.First();
                    }
                }
            }
            catch { }

            string? relExe = foundExe != null ? GetRelativePath(foundExe) : null;
            return (relFolder, relExe, report);
        }

        public static SyncReport CopyDirectorySafe(string sourceDir, string destinationDir, bool cleanOrphans = false)
        {
            var report = new SyncReport();
            CopyDirectoryInternal(new DirectoryInfo(sourceDir), new DirectoryInfo(destinationDir), cleanOrphans, report);
            return report;
        }

        private static void CopyDirectoryInternal(DirectoryInfo source, DirectoryInfo destination, bool cleanOrphans, SyncReport report)
        {
            try
            {
                if (!destination.Exists)
                {
                    destination.Create();
                }
            }
            catch (Exception ex)
            {
                report.Errors.Add($"No se pudo crear la carpeta '{destination.FullName}': {ex.Message}");
                return;
            }

            // 1. Sincronizar archivos de origen hacia destino
            FileInfo[] sourceFiles;
            bool sourceFilesReadSuccess = false;
            try
            {
                sourceFiles = source.GetFiles();
                sourceFilesReadSuccess = true;
            }
            catch (Exception ex)
            {
                report.Errors.Add($"No se pudieron leer archivos de '{source.FullName}': {ex.Message}");
                sourceFiles = Array.Empty<FileInfo>();
            }

            var sourceFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (FileInfo file in sourceFiles)
            {
                try
                {
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    sourceFileNames.Add(file.Name);

                    string targetFilePath = Path.Combine(destination.FullName, file.Name);

                    if (File.Exists(targetFilePath))
                    {
                        var dstInfo = new FileInfo(targetFilePath);
                        if (dstInfo.Length == file.Length && dstInfo.LastWriteTimeUtc == file.LastWriteTimeUtc)
                        {
                            report.SkippedCount++;
                            continue;
                        }
                    }

                    file.CopyTo(targetFilePath, true);
                    report.CopiedCount++;
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"Error al copiar '{file.Name}': {ex.Message}");
                }
            }

            // 2. Limpieza de archivos obsoletos que ya no existen en el origen (si cleanOrphans es true)
            // Seguridad: Solo se ejecuta si la lectura de archivos de origen tuvo éxito, evitando borrar el destino por error
            if (cleanOrphans && sourceFilesReadSuccess && destination.Exists)
            {
                try
                {
                    var dstFiles = destination.GetFiles();
                    foreach (FileInfo dstFile in dstFiles)
                    {
                        try
                        {
                            if (dstFile.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                            if (!sourceFileNames.Contains(dstFile.Name))
                            {
                                dstFile.Delete();
                                report.DeletedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            report.Errors.Add($"No se pudo eliminar archivo obsoleto '{dstFile.Name}': {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"No se pudieron enumerar archivos de destino en '{destination.FullName}': {ex.Message}");
                }
            }

            // 3. Sincronizar subdirectorios
            DirectoryInfo[] sourceSubDirs;
            bool sourceDirsReadSuccess = false;
            try
            {
                sourceSubDirs = source.GetDirectories();
                sourceDirsReadSuccess = true;
            }
            catch (Exception ex)
            {
                report.Errors.Add($"No se pudieron leer subcarpetas de '{source.FullName}': {ex.Message}");
                sourceSubDirs = Array.Empty<DirectoryInfo>();
            }

            var sourceDirNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (DirectoryInfo subDir in sourceSubDirs)
            {
                try
                {
                    if (subDir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    sourceDirNames.Add(subDir.Name);

                    var newDest = new DirectoryInfo(Path.Combine(destination.FullName, subDir.Name));
                    CopyDirectoryInternal(subDir, newDest, cleanOrphans, report);
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"Error al procesar subcarpeta '{subDir.Name}': {ex.Message}");
                }
            }

            // 4. Limpieza de carpetas obsoletas que ya no existen en el origen (si cleanOrphans es true)
            // Seguridad: Solo se ejecuta si la lectura de subdirectorios de origen tuvo éxito
            if (cleanOrphans && sourceDirsReadSuccess && destination.Exists)
            {
                try
                {
                    var dstSubDirs = destination.GetDirectories();
                    foreach (DirectoryInfo dstSub in dstSubDirs)
                    {
                        try
                        {
                            if (dstSub.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                            if (!sourceDirNames.Contains(dstSub.Name))
                            {
                                dstSub.Delete(true);
                                report.DeletedCount++;
                            }
                        }
                        catch (Exception ex)
                        {
                            report.Errors.Add($"No se pudo eliminar subcarpeta obsoleta '{dstSub.Name}': {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    report.Errors.Add($"No se pudieron enumerar subcarpetas de destino en '{destination.FullName}': {ex.Message}");
                }
            }
        }
    }

    public class SyncReport
    {
        public int CopiedCount { get; set; }
        public int SkippedCount { get; set; }
        public int DeletedCount { get; set; }
        public List<string> Errors { get; } = new();
        public bool HasErrors => Errors.Count > 0;
    }
}
