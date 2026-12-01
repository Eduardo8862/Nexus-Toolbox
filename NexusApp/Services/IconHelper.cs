using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class IconHelper
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _availableResourceLogos = InitializeResourceLogos();

        private static HashSet<string> InitializeResourceLogos()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var asm = typeof(IconHelper).Assembly;
                string resName = asm.GetName().Name + ".g.resources";
                using var stream = asm.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    using var reader = new System.Resources.ResourceReader(stream);
                    foreach (System.Collections.DictionaryEntry entry in reader)
                    {
                        if (entry.Key is string key && key.StartsWith("assets/logos/", StringComparison.OrdinalIgnoreCase))
                        {
                            set.Add(key);
                        }
                    }
                }
            }
            catch { }
            return set;
        }

        /// <summary>
        /// Obtiene o extrae el icono para una herramienta según su comando y tipo de icono.
        /// </summary>
        public static ImageSource? GetIcon(string command, string iconKey)
        {
            string cacheKey = $"{iconKey}::{command}";
            if (_cache.TryGetValue(cacheKey, out var cached))
                return cached;

            ImageSource? result = null;

            try
            {
                string baseDir = PortableManager.BaseDirectory;
                string resolvedPath = Path.IsPathRooted(command) ? command : Path.Combine(baseDir, command);

                // 1. Si el archivo existe y es ejecutable o script
                if (File.Exists(resolvedPath))
                {
                    result = ExtractFromFile(resolvedPath);
                }
                else if (Directory.Exists(resolvedPath))
                {
                    // Si la carpeta tiene un icono .ico dedicado, usarlo prioritariamente
                    var icoFiles = Directory.GetFiles(resolvedPath, "*.ico", SearchOption.AllDirectories);
                    if (icoFiles.Length > 0)
                    {
                        result = ExtractFromFile(icoFiles[0]);
                    }

                    if (result == null)
                    {
                        // Buscar y extraer el icono de su ejecutable o script principal
                        string? exeInFolder = ProcessRunner.FindExecutableInFolder(resolvedPath);
                        if (exeInFolder != null && File.Exists(exeInFolder))
                        {
                            result = ExtractFromFile(exeInFolder);
                        }
                    }
                }
                else if (command.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
                         command.Contains("irm ", StringComparison.OrdinalIgnoreCase) ||
                         command.Contains("iex ", StringComparison.OrdinalIgnoreCase))
                {
                    // Icono para powershell / web one-liner
                    string powershellPath = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0\\powershell.exe");
                    if (File.Exists(powershellPath))
                        result = ExtractFromFile(powershellPath);
                }
            }
            catch
            {
                // Silencioso ante fallos de extracción
            }

            _cache[cacheKey] = result;
            return result;
        }

        /// <summary>
        /// Extrae el icono nativo de un archivo (.exe, .ico, .dll, etc.) y lo convierte en BitmapSource.
        /// </summary>
        public static ImageSource? ExtractFromFile(string filePath)
        {
            try
            {
                using var icon = Icon.ExtractAssociatedIcon(filePath);
                if (icon == null) return null;

                IntPtr hIcon = icon.Handle;
                try
                {
                    var bitmapSource = Imaging.CreateBitmapSourceFromHIcon(
                        hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());

                    bitmapSource.Freeze(); // Permite usarlo en múltiples hilos de UI
                    return bitmapSource;
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Obtiene la miniatura o logo oficial para un paquete del catálogo de la nube.
        /// Prioriza Base64 personalizado en el JSON, luego caché local, recursos compilados y ejecutables existentes.
        /// </summary>
        private static string[]? _cachedPortableExeFiles;
        private static DateTime _lastExeCacheTime = DateTime.MinValue;

        private static string[] GetCachedPortableExeFiles()
        {
            if (_cachedPortableExeFiles != null && (DateTime.Now - _lastExeCacheTime).TotalSeconds < 30)
            {
                return _cachedPortableExeFiles;
            }

            try
            {
                if (Directory.Exists(PortableManager.PortableDirectory))
                {
                    _cachedPortableExeFiles = Directory.GetFiles(PortableManager.PortableDirectory, "*.exe", SearchOption.AllDirectories);
                    _lastExeCacheTime = DateTime.Now;
                    return _cachedPortableExeFiles;
                }
            }
            catch { }

            return Array.Empty<string>();
        }

        public static ImageSource? GetCloudLogo(CloudPackageItem package)
        {
            if (package == null) return null;
            return GetCloudLogo(package.Id, package.CustomLogoBase64);
        }

        public static ImageSource? GetCloudLogo(string packageId, string? customLogoBase64 = null)
        {
            if (string.IsNullOrWhiteSpace(packageId)) return null;
            packageId = packageId.ToLowerInvariant().Trim();

            // 0. Si viene un logo personalizado en Base64, decodificarlo (máxima prioridad)
            if (!string.IsNullOrWhiteSpace(customLogoBase64))
            {
                string b64Key = $"cloudlogo::b64::{packageId}::{customLogoBase64.GetHashCode()}";
                if (_cache.TryGetValue(b64Key, out var b64Cached))
                    return b64Cached;

                try
                {
                    byte[] bytes = Convert.FromBase64String(customLogoBase64);
                    using var ms = new MemoryStream(bytes);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    _cache[b64Key] = bitmap;
                    return bitmap;
                }
                catch { }
            }

            string cacheKey = $"cloudlogo::{packageId}";
            if (_cache.TryGetValue(cacheKey, out var cached))
                return cached;

            ImageSource? result = null;

            // 1. Priorizar recursos incrustados en memoria dentro del ejecutable (0 I/O de disco USB)
            if (_availableResourceLogos.Contains($"assets/logos/{packageId}.png"))
            {
                try
                {
                    var uri = new Uri($"pack://application:,,,/Assets/Logos/{packageId}.png", UriKind.Absolute);
                    var sri = Application.GetResourceStream(uri);
                    if (sri != null)
                    {
                        using (sri.Stream)
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = sri.Stream;
                            bitmap.EndInit();
                            bitmap.Freeze();
                            result = bitmap;
                        }
                    }
                }
                catch { }
            }

            // 2. Intentar cargar desde la caché local en PortableApps\.cache\logos\ o .cache\logos\
            if (result == null)
            {
                string[] possibleCaches = new[]
                {
                    Path.Combine(PortableManager.PortableDirectory, ".cache", "logos", $"{packageId}.png"),
                    Path.Combine(PortableManager.BaseDirectory, ".cache", "logos", $"{packageId}.png")
                };

                foreach (var localFile in possibleCaches)
                {
                    if (File.Exists(localFile))
                    {
                        try
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit();
                            bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.UriSource = new Uri(localFile, UriKind.Absolute);
                            bitmap.EndInit();
                            bitmap.Freeze();
                            result = bitmap;
                            break;
                        }
                        catch { }
                    }
                }
            }

            // 3. Intentar cargar desde la carpeta Assets/Logos en disco (desarrollo o portable relativo)
            if (result == null)
            {
                string diskAsset = Path.Combine(PortableManager.BaseDirectory, "Assets", "Logos", $"{packageId}.png");
                if (File.Exists(diskAsset))
                {
                    try
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.UriSource = new Uri(diskAsset, UriKind.Absolute);
                        bitmap.EndInit();
                        bitmap.Freeze();
                        result = bitmap;
                    }
                    catch { }
                }
            }

            // 4. Fallback: buscar si el ejecutable ya fue descargado o existe en PortableApps
            if (result == null)
            {
                try
                {
                    var files = GetCachedPortableExeFiles();
                    foreach (var file in files)
                    {
                        if (Path.GetFileName(file).Contains(packageId, StringComparison.OrdinalIgnoreCase))
                        {
                            result = ExtractFromFile(file);
                            if (result != null) break;
                        }
                    }
                }
                catch { }
            }

            // Guardar en caché siempre (incluso si es null) para evitar repeticiones de I/O en disco
            _cache[cacheKey] = result;

            return result;
        }

        /// <summary>
        /// Convierte cualquier archivo de imagen (.png, .jpg, .ico) o ejecutable (.exe)
        /// en un PNG optimizado de tamaño estándar (48x48) codificado en Base64 para guardarlo en JSON.
        /// </summary>
        public static string? ConvertToOptimizedBase64(string filePath, int targetSize = 48)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

            try
            {
                System.Drawing.Bitmap? bmp = null;
                string ext = Path.GetExtension(filePath).ToLowerInvariant();

                if (ext == ".exe" || ext == ".dll")
                {
                    using var icon = System.Drawing.Icon.ExtractAssociatedIcon(filePath);
                    if (icon != null)
                    {
                        bmp = icon.ToBitmap();
                    }
                }
                else if (ext == ".ico")
                {
                    using var icon = new System.Drawing.Icon(filePath, targetSize, targetSize);
                    bmp = icon.ToBitmap();
                }
                else
                {
                    using var orig = System.Drawing.Image.FromFile(filePath);
                    bmp = new System.Drawing.Bitmap(orig);
                }

                if (bmp == null) return null;

                using (bmp)
                {
                    using var resized = new System.Drawing.Bitmap(targetSize, targetSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = System.Drawing.Graphics.FromImage(resized))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.Clear(System.Drawing.Color.Transparent);

                        float scale = Math.Min((float)targetSize / bmp.Width, (float)targetSize / bmp.Height);
                        int w = Math.Max(1, (int)(bmp.Width * scale));
                        int h = Math.Max(1, (int)(bmp.Height * scale));
                        int x = (targetSize - w) / 2;
                        int y = (targetSize - h) / 2;

                        g.DrawImage(bmp, x, y, w, h);
                    }

                    using var ms = new MemoryStream();
                    resized.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    return Convert.ToBase64String(ms.ToArray());
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
