using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using NexusTools.Models;

namespace NexusTools.Services
{
    /// <summary>
    /// Validador de seguridad para nombres de archivo, rutas de destino, límites de tamaño de descarga,
    /// URLs, IDs de WinGet, hashes SHA-256 y firmas digitales Authenticode (vía WinVerifyTrust).
    /// </summary>
    public static class SecurityValidatorService
    {
        /// <summary>
        /// Límite máximo para instaladores y paquetes portables estándar: 1.5 GB.
        /// </summary>
        public const long MaxStandardDownloadBytes = 1536L * 1024 * 1024;

        /// <summary>
        /// Límite máximo para imágenes de disco ISO/IMG (Windows / Office): 10 GB.
        /// </summary>
        public const long MaxIsoDownloadBytes = 10L * 1024 * 1024 * 1024;

        private static readonly Regex Sha256Regex = new(@"^[a-fA-F0-9]{64}$", RegexOptions.Compiled);
        private static readonly Regex WingetIdRegex = new(@"^(?:msstore:)?[a-zA-Z0-9][a-zA-Z0-9\.\-_+\s]{1,120}$", RegexOptions.Compiled);

        // --- P/Invoke nativo WinVerifyTrust (wintrust.dll) y CryptQueryObject (crypt32.dll) ---
        private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        private const uint WTD_UI_NONE = 2;
        private const uint WTD_REVOKE_WHOLECHAIN = 1;
        private const uint WTD_CHOICE_FILE = 1;
        private const uint WTD_STATEACTION_VERIFY = 1;
        private const uint WTD_STATEACTION_CLOSE = 2;
        private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x00001000;

        private const int CERT_QUERY_OBJECT_FILE = 1;
        private const int CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED = 1 << 10;
        private const int CERT_QUERY_FORMAT_FLAG_BINARY = 1 << 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid pgActionID, ref WINTRUST_DATA pWVTData);

        [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptQueryObject(
            int dwObjectType,
            [MarshalAs(UnmanagedType.LPWStr)] string pvObject,
            int dwExpectedContentTypeFlags,
            int dwExpectedFormatTypeFlags,
            int dwFlags,
            out int pdwMsgAndCertEncodingType,
            out int pdwContentType,
            out int pdwFormatType,
            out IntPtr phCertStore,
            out IntPtr phMsg,
            out IntPtr ppvContext);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern IntPtr CertEnumCertificatesInStore(IntPtr hCertStore, IntPtr pPrevCertContext);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CertCloseStore(IntPtr hCertStore, int dwFlags);

        [DllImport("crypt32.dll", SetLastError = true)]
        private static extern bool CryptMsgClose(IntPtr hCryptMsg);

        /// <summary>
        /// Sanitiza un nombre de archivo eliminando cualquier segmento de ruta (../, \, /) y caracteres inválidos.
        /// Garantiza que FileName sea estrictamente un nombre simple de archivo.
        /// </summary>
        public static string SanitizeFileName(string? rawFileName, string? fallbackId = "app")
        {
            string baseFallback = string.IsNullOrWhiteSpace(fallbackId) ? "app" : Path.GetFileName(fallbackId.Trim());
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                baseFallback = baseFallback.Replace(c, '_');
            }
            if (string.IsNullOrWhiteSpace(baseFallback)) baseFallback = "app";

            if (string.IsNullOrWhiteSpace(rawFileName))
                return $"{baseFallback}.exe";

            string fileOnly = Path.GetFileName(rawFileName.Replace('/', '\\').Trim());
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                fileOnly = fileOnly.Replace(c, '_');
            }

            fileOnly = fileOnly.Replace("..", "_").Trim('.', ' ');

            if (string.IsNullOrWhiteSpace(fileOnly))
                return $"{baseFallback}.exe";

            if (!Path.HasExtension(fileOnly))
                fileOnly += ".exe";

            return fileOnly;
        }

        /// <summary>
        /// Comprueba que la ruta completa resultante permanezca estrictamente dentro del directorio destino.
        /// </summary>
        public static bool IsPathInsideDirectory(string candidatePath, string targetDirectory)
        {
            try
            {
                string fullCandidate = Path.GetFullPath(candidatePath);
                string fullDir = Path.GetFullPath(targetDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                                 + Path.DirectorySeparatorChar;
                return fullCandidate.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Valida que una cadena sea una URL HTTP o HTTPS bien formada.
        /// </summary>
        public static bool IsValidHttpUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
            return (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && !string.IsNullOrWhiteSpace(uri.Host);
        }

        /// <summary>
        /// Valida uno o más hashes SHA-256 separados por punto y coma, coma o espacio.
        /// </summary>
        public static bool IsValidSha256List(string? shaList)
        {
            if (string.IsNullOrWhiteSpace(shaList)) return true;
            var parts = shaList.Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 && parts.All(p => Sha256Regex.IsMatch(p.Trim()));
        }

        /// <summary>
        /// Valida que el identificador de WinGet no contenga metacaracteres de línea de comandos (&amp;, |, ;, ", `, $).
        /// </summary>
        public static bool IsValidWingetId(string? wingetId)
        {
            if (string.IsNullOrWhiteSpace(wingetId)) return true;
            string trimmed = wingetId.Trim();
            char[] forbidden = { '&', '|', ';', '"', '\'', '`', '$', '<', '>', '\r', '\n' };
            if (trimmed.IndexOfAny(forbidden) >= 0) return false;
            return WingetIdRegex.IsMatch(trimmed);
        }

        /// <summary>
        /// Calcula el hash SHA-256 en minúsculas de un archivo en disco.
        /// </summary>
        public static string ComputeFileSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(filePath);
            byte[] hashBytes = sha.ComputeHash(fs);
            return Convert.ToHexStringLower(hashBytes);
        }

        /// <summary>
        /// Verifica la firma digital Authenticode de un ejecutable (.exe / .msi) mediante la API nativa WinVerifyTrust de Windows
        /// y extrae el nombre del editor firmante desde el almacén PKCS#7 incrustado (sin usar APIs obsoletas).
        /// </summary>
        public static (bool IsSigned, bool IsTrustedChain, string? Publisher) VerifyAuthenticodeSignature(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return (false, false, null);

            IntPtr fileInfoPtr = IntPtr.Zero;
            var wvtData = new WINTRUST_DATA();

            try
            {
                var fileInfo = new WINTRUST_FILE_INFO
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                    pcwszFilePath = filePath,
                    hFile = IntPtr.Zero,
                    pgKnownSubject = IntPtr.Zero
                };

                fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
                Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

                wvtData = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    pPolicyCallbackData = IntPtr.Zero,
                    pSIPClientData = IntPtr.Zero,
                    dwUIChoice = WTD_UI_NONE,
                    fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN,
                    dwUnionChoice = WTD_CHOICE_FILE,
                    pFile = fileInfoPtr,
                    dwStateAction = WTD_STATEACTION_VERIFY,
                    hWVTStateData = IntPtr.Zero,
                    pwszURLReference = IntPtr.Zero,
                    dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL,
                    dwUIContext = 0,
                    pSignatureSettings = IntPtr.Zero
                };

                int status = WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref wvtData);
                bool isTrusted = (status == 0);
                string? publisher = ExtractSignerCommonName(filePath);
                bool isSigned = isTrusted || !string.IsNullOrWhiteSpace(publisher);

                return (isSigned, isTrusted, publisher);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("SecurityValidatorService", $"Error verificando firma Authenticode de '{filePath}'", ex);
                return (false, false, null);
            }
            finally
            {
                if (wvtData.hWVTStateData != IntPtr.Zero)
                {
                    wvtData.dwStateAction = WTD_STATEACTION_CLOSE;
                    try { WinVerifyTrust(IntPtr.Zero, WINTRUST_ACTION_GENERIC_VERIFY_V2, ref wvtData); } catch { }
                }
                if (fileInfoPtr != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(fileInfoPtr);
                }
            }
        }

        private static string? ExtractSignerCommonName(string filePath)
        {
            IntPtr hCertStore = IntPtr.Zero;
            IntPtr hMsg = IntPtr.Zero;
            try
            {
                bool ok = CryptQueryObject(
                    CERT_QUERY_OBJECT_FILE,
                    filePath,
                    CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED,
                    CERT_QUERY_FORMAT_FLAG_BINARY,
                    0,
                    out _,
                    out _,
                    out _,
                    out hCertStore,
                    out hMsg,
                    out _);

                if (!ok || hCertStore == IntPtr.Zero)
                    return null;

                IntPtr certContext = CertEnumCertificatesInStore(hCertStore, IntPtr.Zero);
                if (certContext != IntPtr.Zero)
                {
                    using var cert2 = new X509Certificate2(certContext);
                    return cert2.GetNameInfo(X509NameType.SimpleName, false) ?? cert2.Subject;
                }
            }
            catch { }
            finally
            {
                if (hCertStore != IntPtr.Zero) CertCloseStore(hCertStore, 0);
                if (hMsg != IntPtr.Zero) CryptMsgClose(hMsg);
            }
            return null;
        }

        /// <summary>
        /// Comprueba si el editor extraído del certificado Authenticode coincide de manera coherente
        /// con el proveedor esperado a partir del wingetId (p. ej. 'Mozilla.Firefox' -> 'Mozilla Corporation')
        /// o del nombre del paquete, previniendo la suplantación de ejecutables por firmas arbitrarias.
        /// </summary>
        public static bool DoesSignerMatchExpected(string signerPublisher, string? wingetId, string packageName)
        {
            if (string.IsNullOrWhiteSpace(signerPublisher))
                return false;

            // Función local para normalizar texto eliminando caracteres especiales, espacios y mayúsculas
            static string Normalize(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return string.Empty;
                var sb = new StringBuilder();
                foreach (char c in text.ToLowerInvariant())
                {
                    if (char.IsLetterOrDigit(c))
                        sb.Append(c);
                }
                return sb.ToString();
            }

            string normSigner = Normalize(signerPublisher);

            // Si no hay wingetId ni packageName, no se puede inferir proveedor
            if (string.IsNullOrWhiteSpace(wingetId) && string.IsNullOrWhiteSpace(packageName))
                return true;

            var candidates = new List<string>();

            // 1. Extraer tokens del wingetId (convención WinGet: Proveedor.Paquete)
            if (!string.IsNullOrWhiteSpace(wingetId))
            {
                var parts = wingetId.Split(new[] { '.', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var p in parts)
                {
                    string n = Normalize(p);
                    if (n.Length >= 3)
                        candidates.Add(n);
                }
            }

            // 2. Extraer palabras significativas del nombre del paquete (omitiendo palabras genéricas)
            if (!string.IsNullOrWhiteSpace(packageName))
            {
                var words = packageName.Split(new[] { ' ', '-', '_', '.', '(', ')', '[', ']' }, StringSplitOptions.RemoveEmptyEntries);
                var stopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "portable", "setup", "installer", "windows", "win", "x64", "x86", "tool", "tools", "free", "community",
                    "edition", "driver", "universal", "launcher", "client", "app", "pro", "plus", "desktop"
                };

                foreach (var w in words)
                {
                    if (!stopWords.Contains(w) && w.Length >= 3 && !char.IsDigit(w[0]))
                    {
                        candidates.Add(Normalize(w));
                    }
                }
            }

            // 3. Comprobación directa de inclusión
            foreach (var cand in candidates)
            {
                if (cand.Length >= 3 && (normSigner.Contains(cand) || (cand.Length >= 4 && cand.Contains(normSigner))))
                {
                    return true;
                }
            }

            // 4. Mapeos conocidos de autores / empresas donde el nombre comercial difiere de la razón social en el certificado
            var knownEquivalents = new (string VendorKey, string[] SignerTokens)[]
            {
                ("7zip", new[] { "igorpavlov", "igor", "pavlov" }),
                ("winrar", new[] { "alexanderroshal", "roshal", "rarlab", "winrar", "winrargmbh" }),
                ("rarlab", new[] { "alexanderroshal", "roshal", "winrar" }),
                ("videolan", new[] { "videolan", "vlc" }),
                ("vlc", new[] { "videolan", "vlc" }),
                ("cpuid", new[] { "cpuid" }),
                ("piriform", new[] { "piriform", "ccleaner", "gendigital" }),
                ("ccleaner", new[] { "piriform", "ccleaner", "gendigital" }),
                ("crystalmark", new[] { "hiyohiyo", "noriyukimiyazaki", "crystalmark" }),
                ("crystaldisk", new[] { "hiyohiyo", "noriyukimiyazaki", "crystalmark" }),
                ("valve", new[] { "valvesoftware", "valve" }),
                ("gimp", new[] { "gimp", "thegimpteam" }),
                ("wireguard", new[] { "jasondonenfeld", "wireguard", "donenfeld" }),
                ("mozilla", new[] { "mozillacorporation", "mozilla" }),
                ("google", new[] { "googlellc", "google" }),
                ("microsoft", new[] { "microsoftcorporation", "microsoft" }),
                ("anydesk", new[] { "anydesksoftwaregmbh", "anydesk" }),
                ("brave", new[] { "bravesoftware", "brave" }),
                ("telegram", new[] { "telegram", "telegramfzllc" }),
                ("rustdesk", new[] { "rustdesk", "purslane" }),
                ("parsec", new[] { "parseccloud", "parsec" }),
                ("dell", new[] { "dellinc", "dell" }),
                ("hp", new[] { "hpinc", "hewlettpackard", "hp" }),
                ("malwarebytes", new[] { "malwarebytes" }),
                ("obsidian", new[] { "dynalist" }),
                ("notepadplusplus", new[] { "donho", "notepad" }),
                ("notepad++", new[] { "donho", "notepad" }),
                ("rufus", new[] { "akeo", "petepard" }),
                ("bleachbit", new[] { "bleachbit", "andrewzand" }),
                ("iobit", new[] { "iobit", "driverbooster" }),
                ("finalwire", new[] { "finalwire", "aida64" }),
                ("aida64", new[] { "finalwire", "aida64" }),
                ("geekuninstaller", new[] { "thomasmoll", "geekuninstaller" })
            };

            foreach (var (vendorKey, signerTokens) in knownEquivalents)
            {
                bool vendorMatched = candidates.Any(c => c.Contains(vendorKey) || vendorKey.Contains(c));
                if (vendorMatched)
                {
                    if (signerTokens.Any(token => normSigner.Contains(token)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Comprueba si una URL de descarga procede estrictamente de los servidores o CDNs oficiales autenticados de Microsoft.
        /// </summary>
        public static bool IsOfficialMicrosoftDownloadUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return false;

            if (uri.Scheme != Uri.UriSchemeHttps)
                return false;

            string host = uri.Host.ToLowerInvariant();
            return host.EndsWith(".microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                   host.Equals("microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".officecdn.microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                   host.Equals("officecdn.microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith(".live.com", StringComparison.OrdinalIgnoreCase) ||
                   host.Equals("software.download.prss.microsoft.com", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Política explícita de confianza para archivos descargados:
        /// 1. Si hay un hash SHA-256 esperado (en el paquete o en el manifiesto oficial de WinGet/GitHub), exige coincidencia exacta.
        /// 2. Los archivos comprimidos (.zip, .7z, .rar) exigen obligatoriamente un hash SHA-256 verificado, ya que no admiten Authenticode.
        /// 3. Para ejecutables (.exe / .msi) sin hash, exige firma digital Authenticode confiable (WinVerifyTrust == 0)
        ///    y valida que el editor de la firma coincida con el proveedor esperado (wingetId / nombre).
        /// 4. Las imágenes de disco (.iso / .img) exigen obligatoriamente un hash SHA-256 verificado o proceder de CDNs oficiales autenticados de Microsoft.
        /// </summary>
        public static (bool IsTrusted, string? ComputedSha256, string ErrorMessage) VerifyDownloadedFilePolicy(
            string filePath,
            string packageName,
            string? catalogSha256,
            string? manifestSha256,
            string? wingetId = null,
            string? originalFileName = null,
            string? downloadUrl = null,
            string? finalResponseUrl = null)
        {
            if (!File.Exists(filePath))
                return (false, null, "El archivo descargado no existe en disco.");

            string actualHash = ComputeFileSha256(filePath);

            // 1. Si se proporcionó un hash en el manifiesto remoto oficial (WinGet / GitHub) o en el catálogo
            if (!string.IsNullOrWhiteSpace(catalogSha256))
            {
                if (VersionService.MatchesHash(actualHash, catalogSha256))
                {
                    AppLogger.Info("SecurityValidatorService", $"Verificación exitosa por SHA-256 de catálogo para '{packageName}': {actualHash}");
                    return (true, actualHash, string.Empty);
                }

                if (!string.IsNullOrWhiteSpace(manifestSha256) && VersionService.MatchesHash(actualHash, manifestSha256))
                {
                    AppLogger.Info("SecurityValidatorService", $"Verificación exitosa por SHA-256 de manifiesto oficial para '{packageName}': {actualHash}");
                    return (true, actualHash, string.Empty);
                }

                AppLogger.Warn("SecurityValidatorService", $"Bloqueado '{packageName}': hash SHA-256 no coincide. Obtenido={actualHash}");
                string expectedText = !string.IsNullOrWhiteSpace(manifestSha256) ? manifestSha256 : catalogSha256;
                return (false, actualHash,
                    $"Verificación de seguridad bloqueada: el archivo descargado para '{packageName}' no coincide con el hash SHA-256 esperado.\n\n" +
                    $"• Esperado: {expectedText}\n" +
                    $"• Obtenido: {actualHash}");
            }

            if (!string.IsNullOrWhiteSpace(manifestSha256))
            {
                if (VersionService.MatchesHash(actualHash, manifestSha256))
                {
                    AppLogger.Info("SecurityValidatorService", $"Verificación exitosa por SHA-256 de manifiesto oficial para '{packageName}': {actualHash}");
                    return (true, actualHash, string.Empty);
                }

                AppLogger.Warn("SecurityValidatorService", $"Bloqueado '{packageName}': no coincide con el SHA-256 del manifiesto oficial ({manifestSha256}). Obtenido={actualHash}");
                return (false, actualHash,
                    $"Verificación de seguridad bloqueada: el archivo descargado para '{packageName}' no coincide con el hash SHA-256 oficial del manifiesto.\n\n" +
                    $"• Esperado: {manifestSha256}\n" +
                    $"• Obtenido: {actualHash}");
            }

            // 2. Determinar la extensión efectiva usando el nombre original o la ruta del archivo
            string effectiveExt = Path.GetExtension(originalFileName ?? filePath).ToLowerInvariant();

            // Si la extensión resultante es de archivo temporal (.tmp / .part), recuperar la extensión real
            if ((effectiveExt == ".tmp" || effectiveExt == ".part" || string.IsNullOrWhiteSpace(effectiveExt)) && !string.IsNullOrWhiteSpace(originalFileName))
            {
                effectiveExt = Path.GetExtension(originalFileName).ToLowerInvariant();
            }

            if (effectiveExt == ".tmp" || effectiveExt == ".part" || string.IsNullOrWhiteSpace(effectiveExt))
            {
                string nameOnly = Path.GetFileName(filePath);
                int partIdx = nameOnly.IndexOf(".part_", StringComparison.OrdinalIgnoreCase);
                if (partIdx > 0)
                {
                    string preceding = nameOnly.Substring(0, partIdx);
                    string extBeforePart = Path.GetExtension(preceding);
                    if (!string.IsNullOrEmpty(extBeforePart))
                    {
                        effectiveExt = extBeforePart.ToLowerInvariant();
                    }
                }
            }

            // 3. Archivos comprimidos: EXIGIR OBLIGATORIAMENTE HASH SHA-256
            bool isArchive = effectiveExt == ".zip" || effectiveExt == ".7z" || effectiveExt == ".rar" || effectiveExt == ".tar" || effectiveExt == ".gz";
            if (isArchive)
            {
                AppLogger.Warn("SecurityValidatorService", $"Bloqueado archivo comprimido '{packageName}' ({effectiveExt}) por falta de hash SHA-256 verificado. SHA256={actualHash}");
                return (false, actualHash,
                    $"Por seguridad se bloqueó el archivo descargado de '{packageName}':\n\n" +
                    $"• Los archivos comprimidos ({effectiveExt.ToUpperInvariant()}) no admiten firmas digitales Authenticode y requieren obligatoriamente un hash SHA-256 verificado para garantizar su integridad y procedencia.\n" +
                    $"• No se encontró un SHA-256 verificado en el catálogo ni en el repositorio oficial.\n\n" +
                    $"Si confías en la fuente de este archivo, puedes autorizarlo configurando su hash SHA-256 en 'Editar programa':\n{actualHash}");
            }

            // 4. Ejecutables e instaladores (.exe / .msi): exigir firma Authenticode confiable y validar el editor
            if (effectiveExt == ".exe" || effectiveExt == ".msi")
            {
                var (isSigned, isTrusted, publisher) = VerifyAuthenticodeSignature(filePath);
                if (!isSigned || !isTrusted)
                {
                    AppLogger.Warn("SecurityValidatorService", $"Bloqueado '{packageName}': sin SHA-256 y sin firma Authenticode confiable (Firmado={isSigned}, Confiable={isTrusted}, Editor='{publisher ?? "ninguno"}'). SHA256={actualHash}");
                    return (false, actualHash,
                        $"Por seguridad se bloqueó el archivo descargado de '{packageName}':\n\n" +
                        $"• El paquete no tiene un hash SHA-256 configurado ni disponible en WinGet.\n" +
                        $"• El ejecutable tampoco cuenta con una firma digital Authenticode confiable en Windows (Editor detectado: {(string.IsNullOrWhiteSpace(publisher) ? "Sin firma digital" : publisher)}).\n\n" +
                        $"Si confías en este proveedor y el programa no está firmado digitalmente, copia este hash SHA-256 en 'Editar programa' para autorizarlo explícitamente:\n{actualHash}");
                }

                // Validar que el editor de la firma coincida con el proveedor esperado
                if (!string.IsNullOrWhiteSpace(wingetId) && !DoesSignerMatchExpected(publisher ?? string.Empty, wingetId, packageName))
                {
                    AppLogger.Warn("SecurityValidatorService", $"Bloqueado '{packageName}': la firma Authenticode no coincide con el proveedor esperado. Editor en certificado='{publisher}', WinGetId='{wingetId}', Paquete='{packageName}'");
                    return (false, actualHash,
                        $"Por seguridad se bloqueó el ejecutable de '{packageName}':\n\n" +
                        $"• El archivo está firmado digitalmente, pero el editor del certificado (\"{publisher}\") no coincide con el proveedor oficial esperado para \"{wingetId}\".\n" +
                        $"• Esto previene la ejecución de instaladores manipulados o suplantados que hayan sido firmados por otra entidad.\n\n" +
                        $"Si estás seguro de que este instalador es legítimo, puedes autorizarlo configurando su hash SHA-256 en 'Editar programa':\n{actualHash}");
                }

                AppLogger.Info("SecurityValidatorService", $"Verificación exitosa por firma Authenticode confiable para '{packageName}' (Editor='{publisher}', SHA256={actualHash})");
                return (true, actualHash, string.Empty);
            }

            // 5. Imágenes de disco ISO/IMG (.iso / .img):
            // Al ser contenedores de sectores de disco no ejecutables directamente, no admiten firmas Authenticode a nivel de archivo.
            // Por política estricta de integridad, exigen obligatoriamente un hash SHA-256 verificado,
            // salvo que tanto la URL inicial como la URL final tras redirecciones procedan estrictamente de servidores oficiales
            // autenticados por HTTPS de Microsoft (*.microsoft.com, *.officecdn.microsoft.com, *.live.com) sin degradación a HTTP.
            bool isDiscImage = effectiveExt == ".iso" || effectiveExt == ".img";
            if (isDiscImage)
            {
                bool isInitialOfficial = IsOfficialMicrosoftDownloadUrl(downloadUrl);
                bool isFinalOfficial = !string.IsNullOrWhiteSpace(finalResponseUrl) && IsOfficialMicrosoftDownloadUrl(finalResponseUrl);

                if (isInitialOfficial && isFinalOfficial)
                {
                    AppLogger.Info("SecurityValidatorService", $"Imagen de disco '{packageName}' ({effectiveExt}) aceptada por proceder de servidor oficial autenticado de Microsoft (Inicial: '{downloadUrl}', Final: '{finalResponseUrl}'). SHA256={actualHash}");
                    return (true, actualHash, string.Empty);
                }

                string reason = !isInitialOfficial
                    ? $"la URL configurada ('{downloadUrl ?? "desconocida"}') no pertenece a Microsoft o no usa HTTPS"
                    : string.IsNullOrWhiteSpace(finalResponseUrl)
                        ? "no se pudo registrar ni verificar la URL final de respuesta tras la descarga"
                        : $"la redirección final ('{finalResponseUrl}') abandonó el dominio seguro de Microsoft o degradó a HTTP no seguro";

                AppLogger.Warn("SecurityValidatorService", $"Bloqueada imagen de disco '{packageName}' ({effectiveExt}) por falta de hash SHA-256 verificado y origen no verificado ({reason}). SHA256={actualHash}");
                return (false, actualHash,
                    $"Por seguridad se bloqueó la imagen de disco descargada de '{packageName}':\n\n" +
                    $"• Las imágenes de disco ({effectiveExt.ToUpperInvariant()}) no admiten firmas digitales Authenticode y requieren obligatoriamente un hash SHA-256 verificado para garantizar su integridad y procedencia.\n" +
                    $"• La descarga no pudo verificarse como oficial de Microsoft porque {reason}.\n" +
                    $"• No se encontró un SHA-256 verificado en el catálogo ni en el repositorio oficial.\n\n" +
                    $"Si confías en la fuente de esta imagen de disco, puedes autorizarla configurando su hash SHA-256 en 'Editar programa':\n{actualHash}");
            }

            // 6. Cualquier otro tipo de archivo no verificable sin hash
            AppLogger.Warn("SecurityValidatorService", $"Bloqueado '{packageName}': tipo de archivo '{effectiveExt}' no verificable sin hash SHA-256.");
            return (false, actualHash,
                $"Por seguridad se bloqueó el archivo descargado de '{packageName}': el formato '{effectiveExt}' no cuenta con un método de verificación digital confiable sin un hash SHA-256.\n\n" +
                $"Configura su hash SHA-256 en 'Editar programa' para autorizarlo:\n{actualHash}");
        }
    }
}
