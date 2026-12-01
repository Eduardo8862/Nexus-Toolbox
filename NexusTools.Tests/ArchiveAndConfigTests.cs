using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using NexusTools.Models;
using NexusTools.Services;
using Xunit;

namespace NexusTools.Tests
{
    public class ArchiveAndConfigTests : IDisposable
    {
        private readonly string _testDir;

        public ArchiveAndConfigTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "NexusArchiveTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_testDir))
                {
                    Directory.Delete(_testDir, true);
                }
            }
            catch { }
        }

        // =========================================================================
        // PROTECCIÓN CONTRA ZIP SLIP (PortableManager.ExtractZipSafely)
        // =========================================================================

        [Fact]
        public void ExtractZipSafely_ValidEntries_ExtractsSuccessfully()
        {
            string zipPath = Path.Combine(_testDir, "valid.zip");
            string extractDir = Path.Combine(_testDir, "output_valid");

            using (var zipStream = new FileStream(zipPath, FileMode.Create))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("subfolder/tool.exe");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("Dummy executable payload");
            }

            PortableManager.ExtractZipSafely(zipPath, extractDir);

            string extractedFile = Path.Combine(extractDir, "subfolder", "tool.exe");
            Assert.True(File.Exists(extractedFile));
            Assert.Equal("Dummy executable payload", File.ReadAllText(extractedFile));
        }

        [Fact]
        public void ExtractZipSafely_ZipSlipPathTraversal_ThrowsIOExceptionAndPreventsFileCreation()
        {
            string zipPath = Path.Combine(_testDir, "malicious_zipslip.zip");
            string extractDir = Path.Combine(_testDir, "output_victim");
            Directory.CreateDirectory(extractDir);

            // Ruta de escape que el atacante intentaría crear fuera de extractDir
            string escapedTargetFile = Path.Combine(_testDir, "escaped_payload.exe");
            if (File.Exists(escapedTargetFile)) File.Delete(escapedTargetFile);

            // Creamos un archivo ZIP con una entrada maliciosa que intenta escapar
            using (var zipStream = new FileStream(zipPath, FileMode.Create))
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
            {
                var maliciousEntry = archive.CreateEntry("../escaped_payload.exe");
                using var writer = new StreamWriter(maliciousEntry.Open());
                writer.Write("Dangerous payload outside target dir");
            }

            // 1. Debe lanzar IOException inmediatamente al detectar la entrada que intenta escapar
            Assert.Throws<IOException>(() =>
            {
                PortableManager.ExtractZipSafely(zipPath, extractDir);
            });

            // 2. Afirmación estricta de contención: el archivo NUNCA debe haber aparecido fuera de extractDir
            Assert.False(File.Exists(escapedTargetFile), "Vulnerabilidad Zip Slip: se creó un archivo fuera del directorio destino.");
        }

        // =========================================================================
        // RECUPERACIÓN REAL DE CONFIGURACIÓN DESDE .BAK (ConfigService.LoadConfig)
        // =========================================================================

        [Fact]
        public void LoadConfig_CorruptedPrimaryJson_RestoresDataAndRecoversFileFromBackupBak()
        {
            string configDir = ConfigService.PortableAppsDir;
            if (!Directory.Exists(configDir)) Directory.CreateDirectory(configDir);

            string primaryPath = ConfigService.ConfigPath;
            string backupPath = primaryPath + ".bak";

            // Guardar copias previas existentes si el entorno las tiene
            string? prevPrimary = File.Exists(primaryPath) ? File.ReadAllText(primaryPath, Encoding.UTF8) : null;
            string? prevBackup = File.Exists(backupPath) ? File.ReadAllText(backupPath, Encoding.UTF8) : null;

            try
            {
                // 1. Simular archivo principal corrupto (JSON truncado o con datos rotos)
                File.WriteAllText(primaryPath, "{\"Tools\": [ INCOMPLETE TRUNCATED JSON CORRUPTED", Encoding.UTF8);

                // 2. Simular archivo de respaldo .bak íntegro
                var backupItems = new List<ToolItem>
                {
                    new ToolItem
                    {
                        Name = "Herramienta Recuperada de Emergencia",
                        Command = "irm https://get.activated.win | iex",
                        Category = "Activadores"
                    }
                };
                string backupJson = JsonSerializer.Serialize(backupItems, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(backupPath, backupJson, Encoding.UTF8);

                // 3. Ejecutar LoadConfig() real
                List<ToolItem> loaded = ConfigService.LoadConfig();

                // 4. Aserciones
                Assert.NotNull(loaded);
                Assert.Single(loaded);
                Assert.Equal("Herramienta Recuperada de Emergencia", loaded[0].Name);

                // 5. Verificar que LoadConfig restauró físicamente el archivo principal copiando el .bak
                Assert.True(File.Exists(primaryPath));
                string restoredJson = File.ReadAllText(primaryPath, Encoding.UTF8);
                Assert.Contains("Herramienta Recuperada de Emergencia", restoredJson);
            }
            finally
            {
                // Restaurar el entorno a su estado original
                if (prevPrimary != null) File.WriteAllText(primaryPath, prevPrimary, Encoding.UTF8);
                else if (File.Exists(primaryPath)) File.Delete(primaryPath);

                if (prevBackup != null) File.WriteAllText(backupPath, prevBackup, Encoding.UTF8);
                else if (File.Exists(backupPath)) File.Delete(backupPath);
            }
        }

        [Fact]
        public void TryDeserializeConfig_ValidJson_ReturnsItems()
        {
            string configPath = Path.Combine(_testDir, "launcher_config.json");
            var sampleItems = new List<ToolItem>
            {
                new ToolItem { Name = "Test Tool", Command = "PortableApps\\Tools\\test.exe", Category = "General" }
            };

            string json = JsonSerializer.Serialize(sampleItems);
            File.WriteAllText(configPath, json, Encoding.UTF8);

            var method = typeof(ConfigService).GetMethod("TryDeserializeConfig", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(method);

            var result = method.Invoke(null, new object[] { configPath }) as List<ToolItem>;

            Assert.NotNull(result);
            Assert.Single(result);
            Assert.Equal("Test Tool", result[0].Name);
        }

        [Fact]
        public void TryDeserializeConfig_CorruptedJson_ReturnsNull()
        {
            string configPath = Path.Combine(_testDir, "corrupted_config.json");
            File.WriteAllText(configPath, "{ \"Name\": [ Incomplete JSON Corrupt Content !!!", Encoding.UTF8);

            var method = typeof(ConfigService).GetMethod("TryDeserializeConfig", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.NotNull(method);

            var result = method.Invoke(null, new object[] { configPath }) as List<ToolItem>;

            Assert.Null(result);
        }

        [Fact]
        public void CompanionService_ExplicitNone_DisablesAutoDetection()
        {
            string programDir = Path.Combine(_testDir, "ProgramFolder");
            Directory.CreateDirectory(programDir);

            // Archivo de licencia que normalmente sería auto-detectado
            string licenseTxt = Path.Combine(programDir, "driver_booster_licencias.txt");
            File.WriteAllText(licenseTxt, "Serial 12345", Encoding.UTF8);

            // Subcarpeta que normalmente sería auto-detectada
            string subFolder = Path.Combine(programDir, "archivos_extra");
            Directory.CreateDirectory(subFolder);

            string exePath = Path.Combine(programDir, "driver_booster.exe");
            File.WriteAllText(exePath, "dummy exe content");

            var tool = new ToolItem
            {
                Name = "Driver Booster",
                Command = exePath,
                CompanionTxtPath = "none",
                CompanionFolderPath = "none"
            };

            // Debe devolver null porque el usuario lo desactivó explícitamente con "none"
            string? foundTxt = CompanionService.GetCompanionTextFile(tool);
            string? foundFolder = CompanionService.GetCompanionFolder(tool);

            Assert.Null(foundTxt);
            Assert.Null(foundFolder);
        }
    }
}