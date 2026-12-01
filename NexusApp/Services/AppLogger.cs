using System;
using System.Diagnostics;
using System.IO;

namespace NexusTools.Services
{
    /// <summary>
    /// Servicio centralizado de registro estructurado para diagnóstico y auditoría de errores.
    /// Escribe en PortableApps\nexus_diagnostics.log con rotación automática al superar 2 MB.
    /// </summary>
    public static class AppLogger
    {
        private static readonly object _lock = new();
        private const long MaxLogBytes = 2 * 1024 * 1024; // 2 MB

        public static string LogFilePath => Path.Combine(PortableManager.PortableDirectory, "nexus_diagnostics.log");

        public static void Info(string component, string message) => Write("INFO", component, message, null);
        public static void Warn(string component, string message, Exception? ex = null) => Write("WARN", component, message, ex);
        public static void Error(string component, string message, Exception? ex = null) => Write("ERROR", component, message, ex);

        private static void Write(string level, string component, string message, Exception? ex)
        {
            try
            {
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{level}] [{component}] {message}";
                if (ex != null)
                {
                    line += $" | Excepción: {ex.GetType().Name}: {ex.Message}";
                }
                Debug.WriteLine(line);

                lock (_lock)
                {
                    PortableManager.EnsurePortableDirectory();
                    string path = LogFilePath;

                    if (File.Exists(path))
                    {
                        var fi = new FileInfo(path);
                        if (fi.Length > MaxLogBytes)
                        {
                            string oldPath = path + ".old";
                            try
                            {
                                if (File.Exists(oldPath)) File.Delete(oldPath);
                                File.Move(path, oldPath);
                            }
                            catch { }
                        }
                    }

                    File.AppendAllText(path, line + Environment.NewLine, System.Text.Encoding.UTF8);
                }
            }
            catch
            {
                // Nunca interrumpir la ejecución principal si el medio USB está protegido contra escritura
            }
        }
    }
}

