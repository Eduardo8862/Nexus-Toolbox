using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class VersionService
    {
        private static readonly HttpClient _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        static VersionService()
        {
            try
            {
                _httpClient.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36");
                _httpClient.DefaultRequestHeaders.Add("Accept", "*/*");
            }
            catch { }
        }

        private static readonly ConcurrentDictionary<string, (string? Version, string? Url, string? Sha256, DateTime CachedAt)> _remoteCache = new();

        /// <summary>
        /// Detecta la versión local de una herramienta combinando metadatos PE, nombre de archivo y descripción registrada.
        /// Evita falsos positivos en instaladores tipo stub (como Brave/Chrome) cuya cabecera PE reporta la versión del actualizador Omaha (1.3.x).
        /// </summary>
        public static string? DetectLocalVersion(ToolItem tool)
        {
            if (tool == null) return null;

            string? bestVer = DetectLocalVersion(tool.Command);

            if (!string.IsNullOrWhiteSpace(tool.Description))
            {
                var descMatch = Regex.Match(tool.Description.Trim(), @"^v(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
                if (descMatch.Success)
                {
                    string descVer = CleanVersionString(descMatch.Groups[1].Value);
                    if (IsValidVersion(descVer))
                    {
                        if (string.IsNullOrWhiteSpace(bestVer) || IsNewerVersion(descVer, bestVer))
                        {
                            bestVer = descVer;
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(tool.Name))
            {
                var nameMatch = Regex.Match(tool.Name, @"(?:v|_|-|\s)(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
                if (nameMatch.Success)
                {
                    string nameVer = CleanVersionString(nameMatch.Groups[1].Value);
                    if (IsValidVersion(nameVer))
                    {
                        if (string.IsNullOrWhiteSpace(bestVer) || IsNewerVersion(nameVer, bestVer))
                        {
                            bestVer = nameVer;
                        }
                    }
                }
            }

            return bestVer;
        }

        /// <summary>
        /// Detecta la versión local del archivo ejecutable analizando los metadatos PE y el nombre del archivo.
        /// </summary>
        public static string? DetectLocalVersion(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;

            try
            {
                string fullPath = Path.IsPathRooted(command) ? command : Path.Combine(PortableManager.BaseDirectory, command);

                // Si es un directorio, buscar su ejecutable principal
                if (Directory.Exists(fullPath))
                {
                    string? exe = ProcessRunner.FindExecutableInFolder(fullPath);
                    if (exe != null && File.Exists(exe))
                    {
                        fullPath = exe;
                    }
                    else
                    {
                        return null;
                    }
                }

                if (!File.Exists(fullPath)) return null;

                string? peVersion = null;
                string? fileVersion = null;

                // 1. Intentar leer desde las cabeceras PE de Windows
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(fullPath);
                    string? ver = info.ProductVersion ?? info.FileVersion;
                    if (!string.IsNullOrWhiteSpace(ver))
                    {
                        ver = CleanVersionString(ver);
                        if (IsValidVersion(ver) && ver != "1.0.0.0" && ver != "0.0.0.0")
                        {
                            peVersion = ver;
                        }
                    }
                }
                catch { }

                // 2. Extraer desde el nombre del archivo mediante Regex (ej. Rufus_4.7.exe, brave_155.1.97.56.exe)
                string fileName = Path.GetFileNameWithoutExtension(fullPath);
                var match = Regex.Match(fileName, @"(?:v|_|-)?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    string candidate = CleanVersionString(match.Groups[1].Value);
                    if (IsValidVersion(candidate))
                    {
                        fileVersion = candidate;
                    }
                }

                if (!string.IsNullOrWhiteSpace(peVersion) && !string.IsNullOrWhiteSpace(fileVersion))
                {
                    return IsNewerVersion(fileVersion, peVersion) ? fileVersion : peVersion;
                }

                return peVersion ?? fileVersion;
            }
            catch { }

            return null;
        }

        private static string CleanVersionString(string raw)
        {
            // Remover comas y espacios como "1, 68, 0, 0" -> "1.68.0.0"
            string clean = raw.Replace(',', '.').Replace(" ", "").Trim();
            // Remover sufijos de compilación / git hash (ej. 1.68.0+abc123)
            int plusIdx = clean.IndexOf('+');
            if (plusIdx > 0) clean = clean.Substring(0, plusIdx);

            var match = Regex.Match(clean, @"\d+(?:\.\d+)+");
            if (match.Success)
            {
                string v = match.Value;
                // Si termina en .0.0 innecesarios, acortar
                while (v.EndsWith(".0") && v.Count(c => c == '.') > 1)
                {
                    v = v.Substring(0, v.Length - 2);
                }
                return v;
            }

            return clean;
        }

        private static bool IsValidVersion(string v)
        {
            return Regex.IsMatch(v, @"^\d+(?:\.\d+)*$");
        }

        /// <summary>
        /// Normaliza un nombre o ruta de archivo eliminando versiones, extensiones y sufijos comunes
        /// para obtener una clave canónica alfanumérica única (ej: "hwmonitor_1.63.exe" -> "hwmonitor").
        /// </summary>
        public static string CanonicalizeName(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;

            string s = Path.GetFileNameWithoutExtension(input).Trim().ToLowerInvariant();

            // Quitar extensiones de ejecutables/archivos
            s = Regex.Replace(s, @"\.(exe|zip|msi|7z|bat|cmd)$", "", RegexOptions.IgnoreCase);

            // Quitar sufijos de versión (ej: _1.63, -v2.0.1, .3.0.21, _v2605, _14, _6.3.5)
            s = Regex.Replace(s, @"(?:[_\-\.\s]v?|\bv)\d+(?:[\.\-_]\d+)+.*$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"[_\-\.\s]v?\d{2,}.*$", "", RegexOptions.IgnoreCase);

            // Quitar sufijos arquitectónicos y descriptivos comunes
            string[] suffixes = { "setup", "installer", "portable", "win64", "win32", "x64", "x86", "x86_64", "amd64", "ia32", "es", "en", "multilingual" };
            foreach (var suf in suffixes)
            {
                s = Regex.Replace(s, $@"(?:[_\-\.\s]|^){suf}(?:[_\-\.\s]|$)", " ", RegexOptions.IgnoreCase);
            }

            // Dejar sólo caracteres alfanuméricos en minúsculas
            s = Regex.Replace(s, @"[^a-z0-9]", "");

            return s.Trim();
        }

        /// <summary>
        /// Busca el paquete de la nube que corresponde exactamente a una herramienta local
        /// mediante un algoritmo estricto de puntuación que evita falsos positivos.
        /// </summary>
        public static CloudPackageItem? FindMatchingCloudPackage(ToolItem tool, IEnumerable<CloudPackageItem> catalog)
        {
            if (tool == null || catalog == null) return null;

            string toolClean = CanonicalizeName(tool.Name);
            string fileClean = CanonicalizeName(tool.Command);
            bool isInsidePortable = PortableManager.IsInsidePortable(tool.Command);

            CloudPackageItem? bestMatch = null;
            int bestScore = 0;

            foreach (var pkg in catalog)
            {
                string pkgIdClean = CanonicalizeName(pkg.Id);
                string pkgNameClean = CanonicalizeName(pkg.Name);

                // Obtener el segmento identificador significativo de WingetId (evitando dígitos sueltos como "6")
                string wingetClean = string.Empty;
                if (!string.IsNullOrWhiteSpace(pkg.WingetId))
                {
                    var parts = pkg.WingetId.Split('.');
                    for (int i = parts.Length - 1; i >= 0; i--)
                    {
                        string p = parts[i].Trim();
                        // Descartar versiones numéricas puras como "6", "8", "10", "11"
                        if (p.Length >= 3 && !Regex.IsMatch(p, @"^\d+$"))
                        {
                            wingetClean = CanonicalizeName(p);
                            break;
                        }
                    }
                }

                int score = 0;

                // 1. Coincidencia exacta de ID del paquete (Máxima prioridad: 100 puntos)
                if ((!string.IsNullOrEmpty(pkgIdClean) && (pkgIdClean == toolClean || pkgIdClean == fileClean)))
                {
                    score = 100;
                }
                // 2. Coincidencia exacta del nombre del paquete (95 puntos)
                else if ((!string.IsNullOrEmpty(pkgNameClean) && (pkgNameClean == toolClean || pkgNameClean == fileClean)))
                {
                    score = 95;
                }
                // 3. Coincidencia exacta del identificador de Winget (90 puntos)
                else if (!string.IsNullOrEmpty(wingetClean) && wingetClean.Length >= 4 && (wingetClean == toolClean || wingetClean == fileClean))
                {
                    score = 90;
                }
                // 4. Coincidencia de prefijo/sufijo estricto de longitud suficiente (>= 5 caracteres) (70 puntos)
                else if (toolClean.Length >= 5 && pkgIdClean.Length >= 5)
                {
                    if (toolClean.StartsWith(pkgIdClean) || pkgIdClean.StartsWith(toolClean) ||
                        fileClean.StartsWith(pkgIdClean) || pkgIdClean.StartsWith(fileClean))
                    {
                        score = 70;
                    }
                }

                if (score > 0)
                {
                    // Bonificación si ambos son portables o penalización si se intenta reemplazar un ejecutable portable por un instalador
                    if (isInsidePortable)
                    {
                        if (pkg.IsPortable)
                        {
                            score += 15;
                        }
                        else
                        {
                            // Si es una coincidencia exacta de nombre o ID (ej: VLC), se penaliza poco (-10);
                            // pero si es parcial o prefijo, se penaliza fuertemente (-40) para evitar que un instalador suplante una app portable
                            if (score >= 95) score -= 10;
                            else score -= 40;
                        }
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestMatch = pkg;
                    }
                }
            }

            // Umbral mínimo de confianza (requiere al menos 75 puntos)
            return bestScore >= 75 ? bestMatch : null;
        }

        /// <summary>
        /// Obtiene la versión más reciente del paquete en internet, su enlace de descarga y el checksum SHA-256 verificado (si está disponible).
        /// </summary>
        public static async Task<(string? Version, string? DownloadUrl, string? Sha256)> GetLatestVersionAsync(CloudPackageItem package, CancellationToken ct = default)
        {
            if (package == null) return (null, null, null);

            string cacheKey = package.WingetId ?? package.Id;
            if (_remoteCache.TryGetValue(cacheKey, out var cached) && (DateTime.Now - cached.CachedAt).TotalMinutes < 30)
            {
                return (cached.Version, cached.Url, cached.Sha256);
            }

            string? version = null;
            string? downloadUrl = package.DirectUrl;
            string? sha256 = null;

            // 1. Intentar mediante WinGet local CLI (obtiene versión, URL oficial del instalador y checksum SHA-256)
            if (!string.IsNullOrWhiteSpace(package.WingetId) && CloudInstallerService.IsWingetAvailable())
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "winget.exe",
                        Arguments = $"show --id \"{package.WingetId}\" --exact --accept-source-agreements",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        CreateNoWindow = true
                    };

                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

                        string output;
                        try
                        {
                            output = await proc.StandardOutput.ReadToEndAsync(linkedCts.Token);
                            await proc.WaitForExitAsync(linkedCts.Token);
                        }
                        catch (OperationCanceledException)
                        {
                            try { if (!proc.HasExited) proc.Kill(true); } catch { }
                            output = string.Empty;
                        }

                        if (!string.IsNullOrWhiteSpace(output))
                        {
                            var verMatch = Regex.Match(output, @"(?:Versión|Version|Versão|Versione):\s*([^\r\n]+)", RegexOptions.IgnoreCase);
                            if (verMatch.Success)
                            {
                                version = CleanVersionString(verMatch.Groups[1].Value.Trim());
                            }

                            var urlMatch = Regex.Match(output, @"(?:Installer Url|URL del instalador|URL do instalador|URL de l'installeur|Installationsprogramm-URL|URL programma di installazione):\s*(https?://[^\s\r\n]+)", RegexOptions.IgnoreCase);
                            if (urlMatch.Success)
                            {
                                downloadUrl = urlMatch.Groups[1].Value.Trim();
                            }

                            var shaMatches = Regex.Matches(output, @"SHA256[^:\r\n]*:\s*([a-fA-F0-9]{64})", RegexOptions.IgnoreCase);
                            if (shaMatches.Count > 0)
                            {
                                sha256 = string.Join(";", shaMatches.Select(m => m.Groups[1].Value.Trim().ToLowerInvariant()).Distinct());
                            }
                        }
                    }
                }
                catch { }
            }

            // 2. Fallback: API REST de winget.run
            if (string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(package.WingetId))
            {
                try
                {
                    string url = $"https://api.winget.run/v2/packages?query={Uri.EscapeDataString(package.WingetId)}";
                    string json = await _httpClient.GetStringAsync(url, ct);
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("Packages", out var pkgs) && pkgs.GetArrayLength() > 0)
                    {
                        var firstPkg = pkgs[0];
                        if (firstPkg.TryGetProperty("Versions", out var vers) && vers.GetArrayLength() > 0)
                        {
                            version = CleanVersionString(vers[0].GetString() ?? "");
                        }
                    }
                }
                catch { }
            }

            // 3. Fallback: GitHub Releases si el URL es de github
            if (string.IsNullOrWhiteSpace(version) && !string.IsNullOrWhiteSpace(package.DirectUrl) && package.DirectUrl.Contains("github.com"))
            {
                try
                {
                    var ghMatch = Regex.Match(package.DirectUrl, @"github\.com/([^/]+/[^/]+)");
                    if (ghMatch.Success)
                    {
                        string repo = ghMatch.Groups[1].Value;
                        string apiUrl = $"https://api.github.com/repos/{repo}/releases/latest";
                        var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
                        req.Headers.Add("User-Agent", "NexusToolbox/3.0");
                        var resp = await _httpClient.SendAsync(req, ct);
                        if (resp.IsSuccessStatusCode)
                        {
                            string ghJson = await resp.Content.ReadAsStringAsync(ct);
                            using var doc = JsonDocument.Parse(ghJson);
                            if (doc.RootElement.TryGetProperty("tag_name", out var tag))
                            {
                                version = CleanVersionString(tag.GetString() ?? "");
                            }

                            // Determinar el nombre del archivo esperado para asociar correctamente su hash
                            string targetFileName = "";
                            if (!string.IsNullOrWhiteSpace(downloadUrl))
                            {
                                try { targetFileName = Path.GetFileName(new Uri(downloadUrl).AbsolutePath); } catch { }
                            }
                            if (string.IsNullOrWhiteSpace(targetFileName) && !string.IsNullOrWhiteSpace(package.DirectUrl))
                            {
                                try { targetFileName = Path.GetFileName(new Uri(package.DirectUrl).AbsolutePath); } catch { }
                            }
                            if (string.IsNullOrWhiteSpace(targetFileName) && !string.IsNullOrWhiteSpace(package.FileName))
                            {
                                targetFileName = package.FileName;
                            }
                            string targetBase = !string.IsNullOrWhiteSpace(targetFileName) ? Path.GetFileNameWithoutExtension(targetFileName) : "";

                            // Intentar extraer sha256 asociando específicamente el checksum del instalador correcto
                            if (string.IsNullOrWhiteSpace(sha256) && doc.RootElement.TryGetProperty("assets", out var assets) && assets.GetArrayLength() > 0)
                            {
                                foreach (var asset in assets.EnumerateArray())
                                {
                                    string assetName = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                                    bool isChecksumFile = assetName.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase) ||
                                                          assetName.EndsWith(".sha256sum", StringComparison.OrdinalIgnoreCase) ||
                                                          assetName.Equals("checksums.txt", StringComparison.OrdinalIgnoreCase) ||
                                                          assetName.Equals("sha256sum.txt", StringComparison.OrdinalIgnoreCase) ||
                                                          assetName.Equals("sha256sums.txt", StringComparison.OrdinalIgnoreCase) ||
                                                          assetName.Equals("hashes.txt", StringComparison.OrdinalIgnoreCase);

                                    if (isChecksumFile)
                                    {
                                        string? assetDl = asset.TryGetProperty("browser_download_url", out var dl) ? dl.GetString() : null;
                                        if (!string.IsNullOrWhiteSpace(assetDl))
                                        {
                                            try
                                            {
                                                string chkText = await _httpClient.GetStringAsync(assetDl, ct);
                                                var lines = chkText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                                                string? matchedHash = null;

                                                // 1. Buscar coincidencia exacta por nombre de archivo en cada línea del manifiesto de hashes
                                                if (!string.IsNullOrWhiteSpace(targetFileName))
                                                {
                                                    foreach (var line in lines)
                                                    {
                                                        if (line.Contains(targetFileName, StringComparison.OrdinalIgnoreCase))
                                                        {
                                                            var match = Regex.Match(line, @"\b([a-fA-F0-9]{64})\b");
                                                            if (match.Success)
                                                            {
                                                                matchedHash = match.Groups[1].Value.ToLowerInvariant();
                                                                break;
                                                            }
                                                        }
                                                    }

                                                    // 2. Si no coincide el nombre completo pero sí el nombre base
                                                    if (matchedHash == null && targetBase.Length >= 4)
                                                    {
                                                        foreach (var line in lines)
                                                        {
                                                            if (line.Contains(targetBase, StringComparison.OrdinalIgnoreCase))
                                                            {
                                                                var match = Regex.Match(line, @"\b([a-fA-F0-9]{64})\b");
                                                                if (match.Success)
                                                                {
                                                                    matchedHash = match.Groups[1].Value.ToLowerInvariant();
                                                                    break;
                                                                }
                                                            }
                                                        }
                                                    }
                                                }

                                                // 3. Si el asset es un archivo .sha256 dedicado a este instalador o el archivo contiene solo 1 hash
                                                if (matchedHash == null)
                                                {
                                                    bool isDedicatedAsset = !string.IsNullOrWhiteSpace(targetFileName) &&
                                                        (assetName.Contains(targetFileName, StringComparison.OrdinalIgnoreCase) ||
                                                         (!string.IsNullOrWhiteSpace(targetBase) && targetBase.Length >= 4 && assetName.Contains(targetBase, StringComparison.OrdinalIgnoreCase)));

                                                    if (isDedicatedAsset || lines.Length == 1)
                                                    {
                                                        var match = Regex.Match(chkText, @"\b([a-fA-F0-9]{64})\b");
                                                        if (match.Success)
                                                        {
                                                            matchedHash = match.Groups[1].Value.ToLowerInvariant();
                                                        }
                                                    }
                                                }

                                                if (!string.IsNullOrWhiteSpace(matchedHash))
                                                {
                                                    sha256 = matchedHash;
                                                    break;
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            _remoteCache[cacheKey] = (version, downloadUrl, sha256, DateTime.Now);
            return (version, downloadUrl, sha256);
        }

        /// <summary>
        /// Comprueba si el hash actual coincide con uno o más hashes esperados (separados por punto y coma, coma o espacio).
        /// </summary>
        public static bool MatchesHash(string? actualHash, string? expectedHashes)
        {
            if (string.IsNullOrWhiteSpace(actualHash) || string.IsNullOrWhiteSpace(expectedHashes))
                return false;

            var candidates = expectedHashes.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return candidates.Any(c => actualHash.Trim().Equals(c.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Compara dos versiones numéricas. Retorna true si remoteVersion es estrictamente más reciente que localVersion.
        /// </summary>
        public static bool IsNewerVersion(string? remoteVersion, string? localVersion)
        {
            if (string.IsNullOrWhiteSpace(remoteVersion) || string.IsNullOrWhiteSpace(localVersion))
                return false;

            try
            {
                string rClean = Regex.Replace(remoteVersion, @"[^\d\.]", "").Trim('.');
                string lClean = Regex.Replace(localVersion, @"[^\d\.]", "").Trim('.');

                if (string.Equals(rClean, lClean, StringComparison.OrdinalIgnoreCase))
                    return false;

                string[] rParts = rClean.Split('.');
                string[] lParts = lClean.Split('.');

                int max = Math.Max(rParts.Length, lParts.Length);
                for (int i = 0; i < max; i++)
                {
                    int r = (i < rParts.Length && int.TryParse(rParts[i], out int rNum)) ? rNum : 0;
                    int l = (i < lParts.Length && int.TryParse(lParts[i], out int lNum)) ? lNum : 0;

                    if (r > l) return true;
                    if (r < l) return false;
                }
            }
            catch { }

            return false;
        }

        /// <summary>
        /// Descarga la versión más reciente y actualiza la herramienta en la memoria USB de forma transaccional,
        /// validando que la descarga sea un ejecutable o ZIP válido y conservando copia de seguridad ante fallos.
        /// </summary>
        public static async Task<(bool Success, string Message)> UpdateToolAsync(
            ToolItem tool,
            CloudPackageItem package,
            string downloadUrl,
            IProgress<double>? progress,
            CancellationToken ct = default,
            string? expectedSha256 = null)
        {
            if (string.IsNullOrWhiteSpace(downloadUrl))
                return (false, "No se encontró enlace de descarga para la versión actualizada.");

            string oldCommand = tool.Command;
            string oldFullPath = Path.IsPathRooted(oldCommand) ? oldCommand : Path.Combine(PortableManager.BaseDirectory, oldCommand);

            string? backupPath = null;
            string? pathToRestore = oldFullPath;
            string? tempDownloadPath = null;
            string? tempExtractDir = null;

            try
            {
                PortableManager.EnsurePortableDirectory();

                // Determinar extensión y nombre final del archivo con su número de versión
                string ext = Path.GetExtension(downloadUrl);
                if (string.IsNullOrEmpty(ext) || ext.Length > 5) ext = ".exe";

                string cleanBase = CanonicalizeName(tool.Name);
                if (string.IsNullOrWhiteSpace(cleanBase)) cleanBase = CanonicalizeName(package.Id);
                if (string.IsNullOrWhiteSpace(cleanBase)) cleanBase = "app";

                string verSuffix = !string.IsNullOrWhiteSpace(tool.LatestVersion) ? $"_{tool.LatestVersion}" : "";
                string newFileName = $"{cleanBase}{verSuffix}{ext}".Replace(" ", "_");

                if (!newFileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && 
                    !PortableManager.IsSupportedArchive(newFileName) &&
                    !newFileName.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                {
                    newFileName += ".exe";
                }

                // 1. Descargar a archivo temporal primero
                tempDownloadPath = Path.Combine(PortableManager.PortableDirectory, $".tmp_{Guid.NewGuid():N}{ext}");

                string? finalDownloadUrl = null;
                using (var response = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    finalDownloadUrl = response.RequestMessage?.RequestUri?.AbsoluteUri;
                    long totalBytes = response.Content.Headers.ContentLength ?? -1;
                    long maxAllowedBytes = SecurityValidatorService.MaxStandardDownloadBytes;

                    if (totalBytes > maxAllowedBytes)
                    {
                        return (false, $"La descarga supera el límite máximo de tamaño permitido ({totalBytes / 1048576:N0} MB > {maxAllowedBytes / 1048576:N0} MB).");
                    }

                    using var contentStream = await response.Content.ReadAsStreamAsync(ct);
                    using var fileStream = new FileStream(tempDownloadPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                    var buffer = new byte[81920];
                    long totalRead = 0;
                    int bytesRead;

                    while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, ct)) > 0)
                    {
                        totalRead += bytesRead;
                        if (totalRead > maxAllowedBytes)
                        {
                            fileStream.Close();
                            try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                            return (false, $"La descarga fue cancelada por seguridad al superar el límite máximo de tamaño ({maxAllowedBytes / 1048576:N0} MB).");
                        }

                        await fileStream.WriteAsync(buffer, 0, bytesRead, ct);
                        if (progress != null)
                        {
                            if (totalBytes > 0)
                            {
                                progress.Report(Math.Min(100.0, (double)totalRead / totalBytes * 100.0));
                            }
                            else
                            {
                                double approx = Math.Min(95.0, (totalRead / (1024.0 * 1024.0)) * 5.0);
                                progress.Report(approx);
                            }
                        }
                    }

                    progress?.Report(100.0);
                }

                // 2. Validación de integridad de la descarga (PE, MSI o ZIP)
                if (!IsValidExecutableOrZip(tempDownloadPath, package?.FileName))
                {
                    try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                    return (false, "El archivo descargado no es un ejecutable, instalador MSI o ZIP válido (posible error 404/HTML o descarga incompleta). La versión actual se mantuvo intacta.");
                }

                // 2.1 Política explícita de confianza (SHA-256 o firma Authenticode confiable)
                bool isSameUrl = package != null && string.Equals(downloadUrl, package.DirectUrl, StringComparison.OrdinalIgnoreCase);
                bool isNewerVer = !string.IsNullOrWhiteSpace(tool.LatestVersion) && IsNewerVersion(tool.LatestVersion, tool.LocalVersion);
                string? applicableCatalogSha = (isSameUrl && !isNewerVer) ? package?.Sha256 : null;

                var (isTrusted, actualHash, policyError) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                    tempDownloadPath,
                    tool.Name,
                    applicableCatalogSha,
                    expectedSha256,
                    package?.WingetId,
                    originalFileName: newFileName,
                    downloadUrl: downloadUrl,
                    finalResponseUrl: finalDownloadUrl);

                if (!isTrusted)
                {
                    try { if (File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                    return (false, $"{policyError}\nLa versión actual se mantuvo intacta.");
                }

                string finalExePath;

                // 3. Procesar archivo comprimido (.zip / .7z) o ejecutable directo
                if (PortableManager.IsSupportedArchive(tempDownloadPath))
                {
                    tempExtractDir = Path.Combine(PortableManager.PortableDirectory, $".tmp_extract_{Guid.NewGuid():N}");

                    try
                    {
                        PortableManager.ExtractArchiveSafely(tempDownloadPath, tempExtractDir);
                    }
                    catch (Exception ex)
                    {
                        try { Directory.Delete(tempExtractDir, true); } catch { }
                        try { File.Delete(tempDownloadPath); } catch { }
                        return (false, $"El archivo comprimido descargado está corrupto y no se pudo descomprimir: {ex.Message}");
                    }

                    var binaries = Directory.GetFiles(tempExtractDir, "*.*", SearchOption.AllDirectories)
                        .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    if (binaries.Count == 0)
                    {
                        try { Directory.Delete(tempExtractDir, true); } catch { }
                        try { File.Delete(tempDownloadPath); } catch { }
                        return (false, "El archivo comprimido descargado no contenía ningún ejecutable (.exe o .msi). La versión actual se mantuvo intacta.");
                    }

                    string bestExe = binaries.OrderByDescending(f => 
                        (f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? 10 : 0) +
                        (f.Contains("64") ? 3 : 1)).First();

                    // Mover la carpeta extraída a la carpeta final de la herramienta
                    string targetFolder = Path.Combine(PortableManager.PortableDirectory, package?.Name ?? tool.Name);
                    string targetExeName = Path.GetFileName(bestExe);
                    finalExePath = Path.Combine(targetFolder, targetExeName);

                    // Si la carpeta destino existe, hacemos copia de seguridad temporal
                    if (Directory.Exists(targetFolder))
                    {
                        string folderBackup = targetFolder + $"_bak_{Guid.NewGuid():N}";
                        Directory.Move(targetFolder, folderBackup);
                        backupPath = folderBackup;
                        pathToRestore = targetFolder;
                    }

                    Directory.Move(tempExtractDir, targetFolder);
                    tempExtractDir = null; // ya fue movido con éxito
                    try { File.Delete(tempDownloadPath); } catch { }
                }
                else
                {
                    // Guardar en la subcarpeta correspondiente a su categoría
                    string categoryDir = PortableManager.GetCategoryDirectory(tool.Category ?? package?.Category);
                    string targetPath = Path.Combine(categoryDir, newFileName);

                    // 4. Copia de seguridad del ejecutable anterior si existe y es legible
                    if (File.Exists(oldFullPath) && PortableManager.IsInsidePortable(oldFullPath))
                    {
                        try
                        {
                            backupPath = oldFullPath + $".bak_{Guid.NewGuid():N}";
                            File.Copy(oldFullPath, backupPath, overwrite: true);
                        }
                        catch
                        {
                            // Si la versión antigua está bloqueada por el sistema o inaccesible (ej. cuarentena o permisos),
                            // continuamos sin respaldo para permitir instalar la versión actualizada.
                            backupPath = null;
                        }
                    }

                    // Si el destino ya existe y es distinto al anterior, eliminarlo para permitir sobreescritura
                    if (File.Exists(targetPath) && !string.Equals(targetPath, oldFullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(targetPath); } catch { }
                    }

                    File.Move(tempDownloadPath, targetPath, overwrite: true);
                    finalExePath = targetPath;
                }

                // 5. Verificar que el archivo final realmente existe y es ejecutable
                if (!File.Exists(finalExePath) || !IsValidExecutableOrZip(finalExePath))
                {
                    RollbackBackup(pathToRestore, backupPath);
                    return (false, "Falló la verificación del nuevo ejecutable tras la sustitución. Se restauró la versión anterior.");
                }

                // 6. Eliminar archivo antiguo si era un ejecutable diferente dentro de PortableApps
                if (File.Exists(oldFullPath) && !string.Equals(oldFullPath, finalExePath, StringComparison.OrdinalIgnoreCase) && PortableManager.IsInsidePortable(oldFullPath))
                {
                    try
                    {
                        File.SetAttributes(oldFullPath, FileAttributes.Normal);
                        File.Delete(oldFullPath);
                    }
                    catch { }
                }

                // 7. Éxito confirmado: eliminar backup
                CleanBackup(backupPath);

                // 8. Actualizar el paquete en el catálogo con el nuevo hash SHA-256 y URL correspondiente a la versión instalada
                if (package != null)
                {
                    if (!string.IsNullOrWhiteSpace(actualHash))
                    {
                        package.Sha256 = actualHash;
                    }
                    if (!string.IsNullOrWhiteSpace(downloadUrl) && !downloadUrl.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        package.DirectUrl = downloadUrl;
                    }
                }

                // Actualizar las propiedades del ToolItem
                tool.Command = PortableManager.GetRelativePath(finalExePath);
                tool.Architecture = BinaryArchitectureHelper.DetectArchitecture(finalExePath);
                tool.LocalVersion = tool.LatestVersion;
                tool.HasUpdate = false;

                // Actualizar nombre si tenía versión antigua (ej. hwmonitor_1.63 -> hwmonitor_1.68)
                if (Regex.IsMatch(tool.Name, @"(?:v|_|-)?\d+(?:\.\d+)+", RegexOptions.IgnoreCase))
                {
                    tool.Name = Regex.Replace(tool.Name, @"(?:v|_|-)?\d+(?:\.\d+)+", tool.LatestVersion ?? "");
                }

                // Actualizar descripción para incluir la versión nueva
                string baseDesc = !string.IsNullOrWhiteSpace(package?.Description) ? package.Description : tool.Description ?? tool.Name;
                baseDesc = Regex.Replace(baseDesc, @"^v\d+(?:\.\d+)*\s*[-–:]\s*", "");
                tool.Description = $"v{tool.LocalVersion} - {baseDesc}";

                // Extraer nuevo icono
                var newIcon = IconHelper.GetIcon(tool.Command, tool.Icon);
                if (newIcon != null)
                {
                    tool.DisplayIcon = newIcon;
                }

                return (true, $"Actualizado exitosamente a {tool.LocalVersion}");
            }
            catch (IOException ioEx) when ((ioEx.HResult & 0xFFFF) == 32 || (ioEx.HResult & 0xFFFF) == 33)
            {
                RollbackBackup(pathToRestore, backupPath);
                try { if (tempDownloadPath != null && File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                try { if (tempExtractDir != null && Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
                return (false, $"El archivo '{Path.GetFileName(oldFullPath)}' está actualmente abierto o en uso por otra aplicación. Por favor ciérralo antes de actualizarlo.");
            }
            catch (Exception ex)
            {
                RollbackBackup(pathToRestore, backupPath);
                try { if (tempDownloadPath != null && File.Exists(tempDownloadPath)) File.Delete(tempDownloadPath); } catch { }
                try { if (tempExtractDir != null && Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true); } catch { }
                return (false, $"Error al actualizar: {ex.Message}. Se conservó la versión anterior.");
            }
        }

        public static bool IsValidExecutableOrZip(string filePath, string? expectedFileName = null)
        {
            try
            {
                var fi = new FileInfo(filePath);
                if (fi.Length < 512) return false;

                string nameToCheck = !string.IsNullOrWhiteSpace(expectedFileName) ? expectedFileName : Path.GetFileName(filePath);
                string ext = Path.GetExtension(nameToCheck).ToLowerInvariant();
                bool isIsoOrImg = ext == ".iso" || ext == ".img" ||
                                  filePath.Contains(".iso", StringComparison.OrdinalIgnoreCase) ||
                                  filePath.Contains(".img", StringComparison.OrdinalIgnoreCase) ||
                                  (expectedFileName != null && (expectedFileName.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || expectedFileName.EndsWith(".img", StringComparison.OrdinalIgnoreCase)));

                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

                // 1. Validar ejecutables e instaladores binarios de Windows (MZ = 0x4D, 0x5A) y paquetes comprimidos
                byte[] magic = new byte[8];
                int read = fs.Read(magic, 0, 8);
                if (read < 2) return false;

                // MZ = 0x4D, 0x5A (Windows PE Executable / DLL)
                if (magic[0] == 0x4D && magic[1] == 0x5A) return true;

                // PK = 0x50, 0x4B (ZIP archive)
                if (magic[0] == 0x50 && magic[1] == 0x4B) return true;

                // 7z = 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C (7-Zip archive)
                if (read >= 6 && magic[0] == 0x37 && magic[1] == 0x7A && magic[2] == 0xBC && magic[3] == 0xAF && magic[4] == 0x27 && magic[5] == 0x1C) return true;

                // RAR = 0x52, 0x61, 0x72, 0x21 (RAR archive)
                if (read >= 4 && magic[0] == 0x52 && magic[1] == 0x61 && magic[2] == 0x72 && magic[3] == 0x21) return true;

                // OLE Compound Document (MSI installer) = 0xD0, 0xCF, 0x11, 0xE0
                if (read >= 4 && magic[0] == 0xD0 && magic[1] == 0xCF && magic[2] == 0x11 && magic[3] == 0xE0) return true;

                // GZIP = 0x1F, 0x8B (.gz, .tar.gz)
                if (magic[0] == 0x1F && magic[1] == 0x8B) return true;

                // 2. Validar imágenes de disco óptico ISO 9660 / UDF (.iso, .img o archivos de volumen)
                // Se verifica la cabecera estándar de volumen (sectores 16, 17, 18, 19 a 2048 bytes cada uno)
                if (fi.Length >= 32768 + 2048)
                {
                    int[] sectorOffsets = { 32768, 34816, 36864, 38912 };
                    byte[] descBuffer = new byte[6];
                    foreach (int offset in sectorOffsets)
                    {
                        if (fs.Length > offset + 6)
                        {
                            fs.Seek(offset + 1, SeekOrigin.Begin);
                            int readBytes = fs.Read(descBuffer, 0, 5);
                            if (readBytes == 5)
                            {
                                string magicId = System.Text.Encoding.ASCII.GetString(descBuffer, 0, 5);
                                if (magicId == "CD001" || magicId == "BEA01" || magicId == "NSR02" ||
                                    magicId == "NSR03" || magicId == "TEA01" || magicId == "CDROM")
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }

                // 3. Si es imagen .img (disco raw o partición MBR), comprobar firma de arranque de sector 0x55, 0xAA en byte 510
                if (isIsoOrImg && fi.Length >= 512)
                {
                    fs.Seek(510, SeekOrigin.Begin);
                    int b1 = fs.ReadByte();
                    int b2 = fs.ReadByte();
                    if (b1 == 0x55 && b2 == 0xAA)
                    {
                        return true;
                    }
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        private static void RollbackBackup(string? originalPath, string? backupPath)
        {
            if (string.IsNullOrEmpty(backupPath)) return;
            try
            {
                if (File.Exists(backupPath))
                {
                    if (!string.IsNullOrEmpty(originalPath))
                    {
                        File.Copy(backupPath, originalPath, overwrite: true);
                    }
                    File.Delete(backupPath);
                }
                else if (Directory.Exists(backupPath) && !string.IsNullOrEmpty(originalPath))
                {
                    if (Directory.Exists(originalPath)) Directory.Delete(originalPath, true);
                    Directory.Move(backupPath, originalPath);
                }
            }
            catch { }
        }

        private static void CleanBackup(string? backupPath)
        {
            if (string.IsNullOrEmpty(backupPath)) return;
            try
            {
                if (File.Exists(backupPath)) File.Delete(backupPath);
                else if (Directory.Exists(backupPath)) Directory.Delete(backupPath, true);
            }
            catch { }
        }
    }
}
