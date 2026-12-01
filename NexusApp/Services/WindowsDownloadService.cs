using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NexusTools.Services
{
    public class WindowsVersionItem
    {
        public string Key { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string DefaultRelease { get; set; } = "";
        public List<string> SupportedArchitectures { get; set; } = new();
        public string OfficialPortalUrl { get; set; } = "";

        public override string ToString() => DisplayName;
    }

    public class WindowsLanguageItem
    {
        public string FidoName { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Code { get; set; } = "";

        public override string ToString() => DisplayName;
    }

    public class WindowsDownloadOption
    {
        public WindowsVersionItem Version { get; set; } = new();
        public WindowsLanguageItem Language { get; set; } = new();
        public string Architecture { get; set; } = "x64";
        public string DownloadUrl { get; set; } = "";
        public string FileName { get; set; } = "";
        public string EstimatedSize { get; set; } = "~5.5 - 6.5 GB";
    }

    public static class WindowsDownloadService
    {
        public static readonly List<WindowsVersionItem> AvailableVersions = new()
        {
            new WindowsVersionItem
            {
                Key = "Windows 11",
                DisplayName = "Windows 11 (Última versión oficial) — Multi-edición (Home / Pro / Edu)",
                DefaultRelease = "Latest",
                SupportedArchitectures = new List<string> { "x64", "ARM64" },
                OfficialPortalUrl = "https://www.microsoft.com/software-download/windows11"
            },
            new WindowsVersionItem
            {
                Key = "Windows 10",
                DisplayName = "Windows 10 (Versión 22H2 oficial) — Multi-edición (Home / Pro / Edu)",
                DefaultRelease = "22H2",
                SupportedArchitectures = new List<string> { "x64", "x86" },
                OfficialPortalUrl = "https://www.microsoft.com/software-download/windows10"
            }
        };

        public static readonly List<WindowsLanguageItem> AvailableLanguages = new()
        {
            new WindowsLanguageItem { FidoName = "Spanish (Mexico)", DisplayName = "Español (México / Latinoamérica)", Code = "es-mx" },
            new WindowsLanguageItem { FidoName = "Spanish", DisplayName = "Español (España)", Code = "es-es" },
            new WindowsLanguageItem { FidoName = "English", DisplayName = "English (United States)", Code = "en-us" },
            new WindowsLanguageItem { FidoName = "English International", DisplayName = "English (International / UK)", Code = "en-gb" },
            new WindowsLanguageItem { FidoName = "Brazilian Portuguese", DisplayName = "Português (Brasil)", Code = "pt-br" },
            new WindowsLanguageItem { FidoName = "French", DisplayName = "Français (France)", Code = "fr-fr" },
            new WindowsLanguageItem { FidoName = "German", DisplayName = "Deutsch (Deutschland)", Code = "de-de" },
            new WindowsLanguageItem { FidoName = "Italian", DisplayName = "Italiano (Italia)", Code = "it-it" }
        };

        /// <summary>
        /// Obtiene o extrae la ruta del script Fido.ps1.
        /// </summary>
        public static string GetOrExtractFidoScriptPath()
        {
            // 1. Verificar en Assets relativo al BaseDirectory
            string candidate = Path.Combine(PortableManager.BaseDirectory, "Assets", "Fido.ps1");
            if (File.Exists(candidate)) return candidate;

            // 2. Verificar en AppDomain BaseDirectory
            candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Fido.ps1");
            if (File.Exists(candidate)) return candidate;

            // 3. Extraer a la carpeta temporal de NexusTools si está en recursos
            try
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "NexusTools");
                if (!Directory.Exists(tempDir)) Directory.CreateDirectory(tempDir);
                string tempFido = Path.Combine(tempDir, "Fido.ps1");

                var asm = Assembly.GetExecutingAssembly();
                string? resName = asm.GetManifestResourceNames()
                    .FirstOrDefault(r => r.EndsWith("Fido.ps1", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(resName))
                {
                    using var stream = asm.GetManifestResourceStream(resName);
                    if (stream != null)
                    {
                        using var fs = new FileStream(tempFido, FileMode.Create, FileAccess.Write);
                        stream.CopyTo(fs);
                        return tempFido;
                    }
                }
            }
            catch { }

            return candidate;
        }

        /// <summary>
        /// Genera de forma asíncrona el enlace de descarga oficial directo desde los servidores de Microsoft CDN
        /// </summary>
        public static async Task<(bool Success, string? Url, string? ErrorMessage)> GenerateDownloadUrlAsync(
            WindowsVersionItem version,
            WindowsLanguageItem language,
            string architecture,
            CancellationToken ct = default)
        {
            return await Task.Run<(bool Success, string? Url, string? ErrorMessage)>(async () =>
            {
                string fidoPath = GetOrExtractFidoScriptPath();
                if (!File.Exists(fidoPath))
                {
                    return (false, null, $"No se encontró el motor de descarga Fido.ps1 en '{fidoPath}'.");
                }

                string archParam = architecture.Trim().ToLowerInvariant().Contains("86") || architecture.Contains("32")
                    ? "x86"
                    : (architecture.ToLowerInvariant().Contains("arm") ? "ARM64" : "x64");

                // Preparamos argumentos para Fido
                // -Win "Windows 11" -Lang "Spanish" -Arch "x64" -GetUrl
                string args = $"-NoProfile -ExecutionPolicy Bypass -File \"{fidoPath}\" -Win \"{version.Key}\" -Lang \"{language.FidoName}\" -Arch \"{archParam}\" -GetUrl";

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = args,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                    StandardErrorEncoding = System.Text.Encoding.UTF8
                };

                try
                {
                    using var proc = new Process { StartInfo = psi };
                    proc.Start();

                    // Timeout de 100 segundos para dar margen holgado a las múltiples consultas secuenciales de Fido (hasta 30s por petición HTTP)
                    using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(100));
                    using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
                    using var reg = linkedCts.Token.Register(() =>
                    {
                        try { if (!proc.HasExited) proc.Kill(true); } catch { }
                    });

                    var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                    var stderrTask = proc.StandardError.ReadToEndAsync();

                    try
                    {
                        await proc.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        try { if (!proc.HasExited) proc.Kill(true); } catch { }
                        if (ct.IsCancellationRequested)
                        {
                            return (false, null, "La generación de enlace fue cancelada por el usuario.");
                        }
                        return (false, null, "La generación de enlace excedió el tiempo límite de espera de los servidores de Microsoft.");
                    }

                    string stdout = await stdoutTask.ConfigureAwait(false);
                    string stderr = await stderrTask.ConfigureAwait(false);

                    if (ct.IsCancellationRequested)
                    {
                        return (false, null, "La generación de enlace fue cancelada por el usuario.");
                    }

                    // Buscar enlace https://software.download.prss.microsoft.com/...
                    var match = Regex.Match(stdout, @"https?://[^\s""'<>]+\.iso[^\s""'<>]*", RegexOptions.IgnoreCase);
                    if (match.Success)
                    {
                        string foundUrl = match.Value.Trim();
                        return (true, foundUrl, null);
                    }

                    // Analizar mensajes de error conocidos de Microsoft
                    string combined = (stdout + " " + stderr).Trim();

                    if (combined.Contains("Sentinel", StringComparison.OrdinalIgnoreCase) ||
                        combined.Contains("715-123130", StringComparison.OrdinalIgnoreCase) ||
                        combined.Contains("banned by Microsoft", StringComparison.OrdinalIgnoreCase))
                    {
                        return (false, null, "SentinelReject");
                    }

                    if (!string.IsNullOrWhiteSpace(combined))
                    {
                        return (false, null, combined);
                    }

                    return (false, null, "No se recibió respuesta válida de los servidores de Microsoft.");
                }
                catch (Exception ex)
                {
                    return (false, null, $"Error ejecutando el generador de enlaces: {ex.Message}");
                }
            }, ct);
        }

        /// <summary>
        /// Deriva el nombre de archivo limpio a partir de la versión, idioma y arquitectura o de la URL.
        /// </summary>
        public static string DeriveFileName(WindowsVersionItem version, WindowsLanguageItem language, string arch, string? url = null)
        {
            if (!string.IsNullOrEmpty(url))
            {
                var match = Regex.Match(url, @"\/([^\/\?#]+\.iso)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return match.Groups[1].Value;
                }
            }

            string verTag = version.Key.Replace(" ", "");
            return $"{verTag}_{language.Code}_{arch}.iso";
        }
    }
}
