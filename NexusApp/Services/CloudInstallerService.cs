using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class CloudInstallerService
    {
        private static HttpClient _httpClient = CreateDefaultHttpClient();

        internal static HttpClient HttpClientInstance
        {
            get => _httpClient;
            set => _httpClient = value ?? CreateDefaultHttpClient();
        }

        private static HttpClient CreateDefaultHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromMinutes(10)
            };
            try
            {
                client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
                client.DefaultRequestHeaders.Add("Accept", "*/*");
            }
            catch { }
            return client;
        }

        private static bool? _isWingetAvailable;

        public static bool IsWingetAvailable()
        {
            if (_isWingetAvailable.HasValue) return _isWingetAvailable.Value;

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "winget.exe",
                    Arguments = "--version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p != null)
                {
                    p.WaitForExit(3000);
                    _isWingetAvailable = (p.ExitCode == 0);
                    return _isWingetAvailable.Value;
                }
            }
            catch
            {
                _isWingetAvailable = false;
            }

            return false;
        }

        /// <summary>
        /// Instala el paquete silenciosamente en el equipo actual usando WinGet o ejecutable directo.
        /// </summary>
        public static async Task<(bool Success, string Message)> InstallOnLocalMachineAsync(
            CloudPackageItem package,
            Action<string> statusUpdate,
            CancellationToken ct = default)
        {
            statusUpdate($"Preparando instalación de {package.Name}...");

            if (!string.IsNullOrWhiteSpace(package.WingetId) && SecurityValidatorService.IsValidWingetId(package.WingetId) && IsWingetAvailable())
            {
                return await InstallViaWingetAsync(package.WingetId.Trim(), package.Name, statusUpdate, ct);
            }

            // Fallback: Si no hay WinGet pero hay URL directa válida, descargar a carpeta temporal y ejecutar instalador
            if (!string.IsNullOrWhiteSpace(package.DirectUrl) && SecurityValidatorService.IsValidHttpUrl(package.DirectUrl))
            {
                return await InstallViaDirectDownloadAsync(package, statusUpdate, ct);
            }

            return (false, "No se encontró un método de instalación desatendida para este paquete.");
        }

        private static async Task<(bool Success, string Message)> InstallViaWingetAsync(
            string wingetId,
            string packageName,
            Action<string> statusUpdate,
            CancellationToken ct = default)
        {
            statusUpdate($"Instalando {packageName} mediante WinGet...");

            try
            {
                // 1. Intentar ejecución como usuario normal sin forzar UAC
                var psi = new ProcessStartInfo
                {
                    FileName = "winget.exe",
                    Arguments = $"install --id \"{wingetId}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    return (false, "No se pudo iniciar el proceso de WinGet.");
                }

                try
                {
                    await proc.WaitForExitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    try { if (!proc.HasExited) proc.Kill(true); } catch { }
                    return (false, "Instalación cancelada por el usuario.");
                }

                // Códigos de salida comunes de WinGet:
                // 0 = Éxito, -1978335189 (0x8A15002B) = Ya instalado
                if (proc.ExitCode == 0 || proc.ExitCode == -1978335189)
                {
                    return (true, $"{packageName} se instaló correctamente.");
                }

                // Si falló por requerir elevación (UAC), reintentar elevando sólo cuando sea necesario
                if (proc.ExitCode == -1978335215 || proc.ExitCode == 5 || proc.ExitCode == unchecked((int)0x8A150011))
                {
                    statusUpdate($"Reintentando instalación de {packageName} con elevación requerida...");
                    var elevatedPsi = new ProcessStartInfo
                    {
                        FileName = "winget.exe",
                        Arguments = $"install --id \"{wingetId}\" --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity",
                        UseShellExecute = true,
                        Verb = "runas"
                    };

                    using var elevatedProc = Process.Start(elevatedPsi);
                    if (elevatedProc != null)
                    {
                        try
                        {
                            await elevatedProc.WaitForExitAsync(ct);
                        }
                        catch (OperationCanceledException)
                        {
                            try { if (!elevatedProc.HasExited) elevatedProc.Kill(true); } catch { }
                            return (false, "Instalación cancelada por el usuario.");
                        }

                        if (elevatedProc.ExitCode == 0 || elevatedProc.ExitCode == -1978335189)
                        {
                            return (true, $"{packageName} se instaló correctamente.");
                        }
                        return (false, $"WinGet finalizó con código de salida: {elevatedProc.ExitCode}");
                    }
                }

                return (false, $"WinGet finalizó con código de salida: {proc.ExitCode}");
            }
            catch (OperationCanceledException)
            {
                return (false, "Instalación cancelada por el usuario.");
            }
            catch (Exception ex)
            {
                return (false, $"Error al ejecutar WinGet: {ex.Message}");
            }
        }

        private static async Task<(bool Success, string Message)> InstallViaDirectDownloadAsync(
            CloudPackageItem package,
            Action<string> statusUpdate,
            CancellationToken ct = default)
        {
            statusUpdate($"Descargando instalador de {package.Name}...");

            string tempDir = Path.Combine(Path.GetTempPath(), "NexusToolboxInstaller");
            Directory.CreateDirectory(tempDir);
            string safeFileName = SecurityValidatorService.SanitizeFileName(package.FileName, package.Id);
            string tempFile = Path.Combine(tempDir, safeFileName);

            if (!SecurityValidatorService.IsPathInsideDirectory(tempFile, tempDir))
            {
                AppLogger.Error("CloudInstallerService", $"Nombre de archivo rechazado por seguridad: {package.FileName}");
                return (false, "El nombre de archivo del paquete no es válido.");
            }

            try
            {
                bool isDiscImage = safeFileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ||
                                   safeFileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase);
                long maxAllowedBytes = isDiscImage
                    ? SecurityValidatorService.MaxIsoDownloadBytes
                    : SecurityValidatorService.MaxStandardDownloadBytes;

                string? finalDownloadUrl = null;
                using (var response = await _httpClient.GetAsync(package.DirectUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    finalDownloadUrl = response.RequestMessage?.RequestUri?.AbsoluteUri;
                    long totalBytes = response.Content.Headers.ContentLength ?? -1;
                    if (totalBytes > maxAllowedBytes)
                    {
                        return (false, $"El archivo excede el tamaño máximo permitido ({totalBytes / 1048576:N0} MB > {maxAllowedBytes / 1048576:N0} MB).");
                    }

                    using var contentStream = await response.Content.ReadAsStreamAsync(ct);
                    using var fileStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                    var buffer = new byte[81920];
                    long totalRead = 0;
                    int bytesRead;

                    while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                    {
                        totalRead += bytesRead;
                        if (totalRead > maxAllowedBytes)
                        {
                            fileStream.Close();
                            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                            return (false, $"La descarga fue cancelada por seguridad al superar el límite máximo de tamaño ({maxAllowedBytes / 1048576:N0} MB).");
                        }
                        await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                    }
                }

                // 1. Validar integridad de encabezado binario
                if (!VersionService.IsValidExecutableOrZip(tempFile, safeFileName))
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                    return (false, "El instalador descargado no es un ejecutable o paquete MSI válido (posible error 404/HTML o descarga incompleta).");
                }

                // 2. Política explícita de confianza: verificar SHA-256 (catálogo o manifiesto oficial) o firma Authenticode confiable
                string? manifestSha = null;
                if (!string.IsNullOrWhiteSpace(package.WingetId) || (package.DirectUrl != null && package.DirectUrl.Contains("github.com")))
                {
                    var (_, _, remoteSha) = await VersionService.GetLatestVersionAsync(package, ct);
                    manifestSha = remoteSha;
                }

                var (isTrusted, computedSha, policyError) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                    tempFile,
                    package.Name,
                    package.Sha256,
                    manifestSha,
                    package.WingetId,
                    originalFileName: safeFileName,
                    downloadUrl: package.DirectUrl,
                    finalResponseUrl: finalDownloadUrl);

                if (!isTrusted)
                {
                    try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                    return (false, policyError);
                }

                if (!string.IsNullOrWhiteSpace(computedSha) && !string.IsNullOrWhiteSpace(manifestSha) && VersionService.MatchesHash(computedSha, manifestSha))
                {
                    package.Sha256 = computedSha;
                }

                statusUpdate($"Iniciando {package.Name}...");

                // Imágenes de disco (.iso, .img): montar unidad virtual y confirmar inicio de setup.exe
                if (tempFile.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || tempFile.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
                {
                    statusUpdate($"Montando imagen {Path.GetFileName(tempFile)} e iniciando instalador...");
                    var (success, message) = await ProcessRunner.RunIsoAsync(tempFile, openExplorerOnly: false, asAdmin: true);
                    return (success, message);
                }

                ProcessStartInfo psi;
                if (tempFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    psi = new ProcessStartInfo
                    {
                        FileName = "msiexec.exe",
                        Arguments = $"/i \"{tempFile}\" /qb",
                        UseShellExecute = true
                    };
                }
                else
                {
                    psi = new ProcessStartInfo
                    {
                        FileName = tempFile,
                        UseShellExecute = true
                    };
                }

                using var proc = Process.Start(psi);
                if (proc == null) return (false, "No se pudo iniciar el instalador descargado.");

                try
                {
                    await proc.WaitForExitAsync(ct);
                }
                catch (OperationCanceledException)
                {
                    try { if (!proc.HasExited) proc.Kill(true); } catch { }
                    return (false, "Instalación cancelada por el usuario.");
                }

                // Validar código de salida (0 = éxito, 3010 = éxito con reinicio requerido)
                if (proc.ExitCode == 0 || proc.ExitCode == 3010)
                {
                    return (true, $"{package.Name} se instaló con éxito.");
                }

                return (false, $"El instalador de {package.Name} finalizó con código: {proc.ExitCode}");
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                return (false, "Instalación cancelada por el usuario.");
            }
            catch (Exception ex)
            {
                return (false, $"Error durante la instalación directa: {ex.Message}");
            }
        }

        /// <summary>
        /// Descarga la herramienta en su subcarpeta correspondiente organizada por categoría dentro de PortableApps\
        /// (ej. PortableApps\Drivers, PortableApps\Navegadores, etc.).
        /// </summary>
        public static async Task<(bool Success, string Message, string? SavedPath)> DownloadToUsbAsync(
            CloudPackageItem package,
            IProgress<double>? progress,
            CancellationToken ct)
        {
            string fileName = SecurityValidatorService.SanitizeFileName(package.FileName, package.Id);
            string targetDir;

            // Si es una imagen ISO o IMG (o categoría de Sistemas Operativos), guardarla preferentemente en la carpeta raíz ISO\ de Ventoy si existe
            if (fileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || 
                fileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase) || 
                string.Equals(package.Category, "Sistemas Operativos", StringComparison.OrdinalIgnoreCase) ||
                package.Id == "microsoft_windows")
            {
                string isoDir = Path.Combine(PortableManager.BaseDirectory, "ISO");
                if (Directory.Exists(isoDir))
                {
                    targetDir = isoDir;
                }
                else
                {
                    string isosDir = Path.Combine(PortableManager.BaseDirectory, "ISOS");
                    if (Directory.Exists(isosDir))
                    {
                        targetDir = isosDir;
                    }
                    else
                    {
                        targetDir = PortableManager.GetCategoryDirectory(package.Category);
                    }
                }
            }
            else
            {
                targetDir = PortableManager.GetCategoryDirectory(package.Category);
            }

            string destPath = Path.Combine(targetDir, fileName);
            if (!SecurityValidatorService.IsPathInsideDirectory(destPath, targetDir))
            {
                AppLogger.Error("CloudInstallerService", $"Ruta de descarga fuera del directorio destino rechazada: {destPath}");
                return (false, "El nombre de archivo configurado para este paquete no es válido.", null);
            }

            // 1. Descarga vía DirectUrl
            if (!string.IsNullOrWhiteSpace(package.DirectUrl) && SecurityValidatorService.IsValidHttpUrl(package.DirectUrl))
            {
                string fileExt = Path.GetExtension(fileName);
                string baseName = Path.GetFileNameWithoutExtension(fileName);
                string tempDownloadPath = Path.Combine(targetDir, $"{baseName}.part_{Guid.NewGuid():N}{fileExt}");
                try
                {
                    bool isDiscImage = fileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ||
                                       fileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(package.Category, "Sistemas Operativos", StringComparison.OrdinalIgnoreCase) ||
                                       package.Id == "microsoft_windows";

                    long maxAllowedBytes = isDiscImage
                        ? SecurityValidatorService.MaxIsoDownloadBytes
                        : SecurityValidatorService.MaxStandardDownloadBytes;

                    string? finalDownloadUrl = null;
                    using (var response = await _httpClient.GetAsync(package.DirectUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        response.EnsureSuccessStatusCode();
                        finalDownloadUrl = response.RequestMessage?.RequestUri?.AbsoluteUri;
                        long totalBytes = response.Content.Headers.ContentLength ?? -1;
                        if (totalBytes > maxAllowedBytes)
                        {
                            return (false, $"El archivo supera el tamaño máximo permitido ({totalBytes / 1048576:N0} MB > {maxAllowedBytes / 1048576:N0} MB).", null);
                        }

                        string? mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();

                        // Si el servidor devolvió HTML o XML en lugar de un binario (p. ej. error de sesión o enlace expirado)
                        if (mediaType != null && (mediaType.Contains("html") || mediaType.Contains("xml") || mediaType.Contains("json")))
                        {
                            return (false, "El servidor devolvió una página web de error (HTML/XML) en lugar del archivo. Es posible que el enlace oficial de Microsoft haya caducado (suelen durar 24 horas). Vuelve a abrir el diálogo de configuración para obtener un enlace nuevo.", null);
                        }

                        using (var contentStream = await response.Content.ReadAsStreamAsync(ct))
                        using (var fileStream = new FileStream(tempDownloadPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            var buffer = new byte[81920];
                            long totalBytesRead = 0;
                            int bytesRead;

                            while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                            {
                                totalBytesRead += bytesRead;
                                if (totalBytesRead > maxAllowedBytes)
                                {
                                    fileStream.Close();
                                    try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                                    return (false, $"La descarga fue cancelada por seguridad al superar el límite máximo de tamaño ({maxAllowedBytes / 1048576:N0} MB).", null);
                                }

                                await fileStream.WriteAsync(buffer, 0, bytesRead, ct);

                                if (totalBytes > 0 && progress != null)
                                {
                                    progress.Report((double)totalBytesRead / totalBytes * 100.0);
                                }
                            }

                            // Comprobar si la descarga terminó prematuramente antes de transferir todos los bytes esperados
                            if (totalBytes > 0 && totalBytesRead < totalBytes)
                            {
                                try { fileStream.Close(); if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                                return (false, $"La descarga se interrumpió antes de completarse ({totalBytesRead / 1048576:N0} MB de {totalBytes / 1048576:N0} MB). Verifica tu conexión y vuelve a intentarlo.", null);
                            }
                        }
                    }

                    // Validar integridad binaria del archivo descargado
                    if (!VersionService.IsValidExecutableOrZip(tempDownloadPath, fileName))
                    {
                        try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                        string err = isDiscImage
                            ? "La imagen ISO/IMG descargada no tiene una estructura de disco válida (posible enlace caducado, descarga incompleta o respuesta HTML de Microsoft)."
                            : "El archivo descargado no es un instalador o ejecutable válido (posible error 404/HTML o descarga incompleta del servidor).";
                        return (false, err, null);
                    }

                    // Para imágenes completas de Windows / Office, comprobar que el tamaño sea razonable (> 500 MB)
                    if (isDiscImage)
                    {
                        var fi = new FileInfo(tempDownloadPath);
                        if (fi.Length < 500L * 1024 * 1024)
                        {
                            try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                            return (false, $"El archivo descargado ({fi.Length / 1048576:N0} MB) es demasiado pequeño para ser una imagen ISO de Windows u Office (se esperaban ~5 a 8 GB). El enlace oficial pudo haber caducado.", null);
                        }
                    }

                    // Política explícita de confianza: verificar SHA-256 (catálogo o manifiesto oficial) o firma Authenticode confiable
                    string? manifestSha = null;
                    if (!string.IsNullOrWhiteSpace(package.WingetId) || (package.DirectUrl != null && package.DirectUrl.Contains("github.com")))
                    {
                        var (_, _, remoteSha) = await VersionService.GetLatestVersionAsync(package, ct);
                        manifestSha = remoteSha;
                    }

                    var (isTrusted, computedHash, policyError) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                        tempDownloadPath,
                        package.Name,
                        package.Sha256,
                        manifestSha,
                        package.WingetId,
                        originalFileName: fileName,
                        downloadUrl: package.DirectUrl,
                        finalResponseUrl: finalDownloadUrl);

                    if (!isTrusted)
                    {
                        try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                        return (false, policyError, null);
                    }

                    bool verifiedByHash = (!string.IsNullOrWhiteSpace(package.Sha256) && VersionService.MatchesHash(computedHash, package.Sha256)) ||
                                          (!string.IsNullOrWhiteSpace(manifestSha) && VersionService.MatchesHash(computedHash, manifestSha));
                    if (verifiedByHash && !string.IsNullOrWhiteSpace(computedHash))
                    {
                        package.Sha256 = computedHash;
                    }

                    // Si es portable y vino empaquetado en .zip o .7z, extraer a su propia carpeta de forma transaccional
                    if (package.IsPortable && (PortableManager.IsSupportedArchive(destPath) || PortableManager.IsSupportedArchive(fileName)))
                    {
                        string safeFolder = package.Name;
                        foreach (char c in Path.GetInvalidFileNameChars())
                        {
                            safeFolder = safeFolder.Replace(c, '_');
                        }
                        string extractDir = Path.Combine(targetDir, safeFolder);
                        string tempExtract = Path.Combine(targetDir, $".tmp_extract_{Guid.NewGuid():N}");
                        string? folderBackup = null;

                        try
                        {
                            PortableManager.ExtractArchiveSafely(tempDownloadPath, tempExtract);

                            var binaries = Directory.GetFiles(tempExtract, "*.*", SearchOption.AllDirectories)
                                .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                                .ToList();

                            if (binaries.Count == 0)
                            {
                                try { Directory.Delete(tempExtract, true); } catch { }
                                try { File.Delete(tempDownloadPath); } catch { }
                                return (false, "El archivo comprimido descargado no contenía ningún ejecutable (.exe o .msi).", null);
                            }

                            string bestExeFull = binaries.OrderByDescending(f =>
                                (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? 10 : 0) +
                                (f.Contains("64") ? 3 : 1)).First();

                            string bestExeRel = Path.GetRelativePath(tempExtract, bestExeFull);

                            // Transacción segura: si la carpeta destino ya existía, respaldarla antes de mover
                            if (Directory.Exists(extractDir))
                            {
                                folderBackup = extractDir + $"_bak_{Guid.NewGuid():N}";
                                Directory.Move(extractDir, folderBackup);
                            }

                            Directory.Move(tempExtract, extractDir);

                            // Si el movimiento fue exitoso, limpiar el respaldo temporal anterior
                            if (folderBackup != null && Directory.Exists(folderBackup))
                            {
                                try { Directory.Delete(folderBackup, true); } catch { }
                            }

                            try { File.Delete(tempDownloadPath); } catch { }

                            destPath = Path.Combine(extractDir, bestExeRel);
                            string catFolder = PortableManager.SanitizeCategoryName(package.Category);
                            return (true, $"Descarga completada en PortableApps\\{catFolder}\\{Path.GetFileName(destPath)}", destPath);
                        }
                        catch (Exception exZip)
                        {
                            // En caso de fallo a mitad de la extracción o movimiento, restaurar la versión anterior intacta
                            if (folderBackup != null && Directory.Exists(folderBackup) && !Directory.Exists(extractDir))
                            {
                                try { Directory.Move(folderBackup, extractDir); } catch { }
                            }
                            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, true); } catch { }
                            try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                            return (false, $"Error al descomprimir archivo portable: {exZip.Message}", null);
                        }
                    }

                    // Mover archivo temporal al destino final con protección transaccional y respaldo
                    string? fileBackup = null;
                    try
                    {
                        if (File.Exists(destPath))
                        {
                            fileBackup = destPath + $".old_bak_{Guid.NewGuid():N}";
                            File.Move(destPath, fileBackup);
                        }

                        File.Move(tempDownloadPath, destPath);

                        // Si el movimiento fue exitoso, eliminar el respaldo anterior
                        if (fileBackup != null && File.Exists(fileBackup))
                        {
                            try { File.Delete(fileBackup); } catch { }
                        }
                    }
                    catch (Exception exMove)
                    {
                        // Si falla el movimiento, restaurar el archivo original para no perderlo
                        if (fileBackup != null && File.Exists(fileBackup) && !File.Exists(destPath))
                        {
                            try { File.Move(fileBackup, destPath); } catch { }
                        }
                        try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                        return (false, $"Error al ubicar el archivo descargado en el destino final: {exMove.Message}", null);
                    }

                    string categoryFolder = PortableManager.SanitizeCategoryName(package.Category);
                    return (true, $"Descarga completada en PortableApps\\{categoryFolder}\\{Path.GetFileName(destPath)}", destPath);
                }
                catch (OperationCanceledException)
                {
                    try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                    return (false, "Descarga cancelada por el usuario.", null);
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                    return (false, $"Error al descargar: {ex.Message}", null);
                }
            }

            // 2. Si no hay DirectUrl pero hay WinGet disponible, usar `winget download`
            if (!string.IsNullOrWhiteSpace(package.WingetId) && IsWingetAvailable())
            {
                if (package.WingetId.StartsWith("msstore:", StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "Los paquetes de Microsoft Store (msstore) no admiten descarga directa al USB vía WinGet; ingresa un enlace directo (EXE) en 'Editar software' para descargarlo.", null);
                }
                try
                {
                    progress?.Report(20);
                    // Capturar snapshot de archivos existentes antes de la descarga
                    var filesBefore = Directory.Exists(targetDir)
                        ? new HashSet<string>(Directory.GetFiles(targetDir), StringComparer.OrdinalIgnoreCase)
                        : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    var psi = new ProcessStartInfo
                    {
                        FileName = "winget.exe",
                        Arguments = $"download --id \"{package.WingetId}\" --download-directory \"{targetDir}\" --accept-package-agreements --accept-source-agreements",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        try
                        {
                            await proc.WaitForExitAsync(ct);
                        }
                        catch (OperationCanceledException)
                        {
                            try { if (!proc.HasExited) proc.Kill(true); } catch { }
                            return (false, "Descarga cancelada por el usuario.", null);
                        }
                        progress?.Report(90);

                        if (proc.ExitCode != 0)
                        {
                            return (false, $"WinGet finalizó con código de salida: {proc.ExitCode}", null);
                        }

                        // Limpiar archivos de manifiesto .yaml descargados por WinGet
                        if (Directory.Exists(targetDir))
                        {
                            foreach (var yaml in Directory.GetFiles(targetDir, "*.yaml"))
                            {
                                try { File.Delete(yaml); } catch { }
                            }
                        }

                        // Identificar el archivo instalador real recién descargado por WinGet
                        string? actualDownloadedPath = null;
                        if (Directory.Exists(targetDir))
                        {
                            var filesAfter = Directory.GetFiles(targetDir);
                            var newFiles = filesAfter
                                .Where(f => !filesBefore.Contains(f) &&
                                            (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                             f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ||
                                             f.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) ||
                                             f.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                                             PortableManager.IsSupportedArchive(f)))
                                .OrderByDescending(f => new FileInfo(f).LastWriteTimeUtc)
                                .ToList();

                            if (newFiles.Count > 0)
                            {
                                actualDownloadedPath = newFiles[0];
                            }
                            else if (File.Exists(destPath))
                            {
                                actualDownloadedPath = destPath;
                            }
                            else
                            {
                                // Si WinGet sobreescribió un instalador con el nombre del paquete o similar
                                var matching = filesAfter
                                    .Where(f => Path.GetFileName(f).Contains(package.Name, StringComparison.OrdinalIgnoreCase) ||
                                                Path.GetFileName(f).Contains(package.Id, StringComparison.OrdinalIgnoreCase))
                                    .OrderByDescending(f => new FileInfo(f).LastWriteTimeUtc)
                                    .FirstOrDefault();
                                if (matching != null) actualDownloadedPath = matching;
                            }
                        }

                        if (actualDownloadedPath != null && File.Exists(actualDownloadedPath))
                        {
                            if (!VersionService.IsValidExecutableOrZip(actualDownloadedPath, package.FileName))
                            {
                                try { File.Delete(actualDownloadedPath); } catch { }
                                return (false, "El paquete descargado por WinGet no superó la verificación de integridad binaria.", null);
                            }

                            if (!string.IsNullOrWhiteSpace(package.Sha256))
                            {
                                using var sha = System.Security.Cryptography.SHA256.Create();
                                using var fs = File.OpenRead(actualDownloadedPath);
                                byte[] hashBytes = sha.ComputeHash(fs);
                                string computedHash = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();

                                if (!VersionService.MatchesHash(computedHash, package.Sha256))
                                {
                                    // Si no coincide con el hash previo del catálogo, verificar contra el SHA-256 oficial
                                    // de la versión descargada según el manifiesto oficial de WinGet
                                    bool verifiedByOfficialWinget = false;
                                    string? officialWingetSha = null;

                                    if (!string.IsNullOrWhiteSpace(package.WingetId))
                                    {
                                        var (_, _, wingetSha) = await VersionService.GetLatestVersionAsync(package);
                                        officialWingetSha = wingetSha;
                                        if (VersionService.MatchesHash(computedHash, wingetSha))
                                        {
                                            verifiedByOfficialWinget = true;
                                            package.Sha256 = computedHash;
                                        }
                                    }

                                    if (!verifiedByOfficialWinget)
                                    {
                                        try { File.Delete(actualDownloadedPath); } catch { }
                                        string msg = !string.IsNullOrWhiteSpace(officialWingetSha)
                                            ? $"El instalador descargado por WinGet no coincide con el hash SHA-256 oficial del manifiesto.\nEsperado: {officialWingetSha}\nObtenido: {computedHash}"
                                            : $"El instalador descargado por WinGet ({computedHash}) no coincide con el hash guardado en el catálogo ({package.Sha256}) y no se pudo verificar contra el manifiesto.\n\nNota: Si el paquete fue actualizado en el repositorio a una versión más reciente, puedes editar el paquete en 'Editar software' para actualizar su hash SHA-256 o dejarlo en blanco para confiar en la comprobación criptográfica nativa de WinGet.";
                                        return (false, msg, null);
                                    }
                                }
                            }

                            progress?.Report(100);
                            string categoryFolder = PortableManager.SanitizeCategoryName(package.Category);
                            return (true, $"Descargado a PortableApps\\{categoryFolder} mediante WinGet.", actualDownloadedPath);
                        }

                        return (false, "WinGet finalizó pero no se localizó el archivo descargado en la carpeta destino.", null);
                    }
                }
                catch (OperationCanceledException)
                {
                    return (false, "Descarga cancelada por el usuario.", null);
                }
                catch (Exception ex)
                {
                    return (false, $"Error en winget download: {ex.Message}", null);
                }
            }

            return (false, "Este paquete no cuenta con URL de descarga directa.", null);
        }
    }
}
