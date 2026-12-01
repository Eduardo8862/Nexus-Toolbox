using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NexusTools.Services;
using Xunit;

namespace NexusTools.Tests
{
    public class SecurityValidatorServiceTests : IDisposable
    {
        private readonly string _testDir;

        public SecurityValidatorServiceTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "NexusSecurityTests_" + Guid.NewGuid().ToString("N"));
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

        private string CreateTempFile(string fileName, string content)
        {
            string fullPath = Path.Combine(_testDir, fileName);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(fullPath, content, Encoding.UTF8);
            return fullPath;
        }

        // =========================================================================
        // REGLA 1: Rechazar nombres de archivo y rutas que intenten salir del destino
        // =========================================================================

        [Fact]
        public void IsPathInsideDirectory_ValidSubPath_ReturnsTrue()
        {
            string targetDir = Path.Combine(_testDir, "PortableApps");
            Directory.CreateDirectory(targetDir);

            string safeFilePath = Path.Combine(targetDir, "Navegadores", "firefox.exe");
            bool isInside = SecurityValidatorService.IsPathInsideDirectory(safeFilePath, targetDir);

            Assert.True(isInside);
        }

        [Fact]
        public void IsPathInsideDirectory_PathTraversalAttempt_ReturnsFalse()
        {
            string targetDir = Path.Combine(_testDir, "PortableApps");
            Directory.CreateDirectory(targetDir);

            string escapePath = Path.Combine(targetDir, "..", "Windows", "System32", "calc.exe");
            bool isInside = SecurityValidatorService.IsPathInsideDirectory(escapePath, targetDir);

            Assert.False(isInside);
        }

        [Fact]
        public void SanitizeFileName_PathTraversalChars_RemovesDangerousComponents()
        {
            string maliciousName = @"..\..\Windows\explorer.exe";
            string sanitized = SecurityValidatorService.SanitizeFileName(maliciousName, "fallback.exe");

            Assert.DoesNotContain("..", sanitized);
            Assert.DoesNotContain(@"\", sanitized);
            Assert.DoesNotContain("/", sanitized);
        }

        // =========================================================================
        // REGLA 2: Aceptar solo URL HTTPS de dominios Microsoft permitidos para ISO/IMG
        // =========================================================================

        [Theory]
        [InlineData("https://software.download.prss.microsoft.com/dbazure/Win11_24H2_Spanish_x64.iso", true)]
        [InlineData("https://officecdn.microsoft.com/pr/492350f6-3a01-4f97-b9c0-c7c6ddf67d60/media/es-es/ProPlus2024Retail.img", true)]
        [InlineData("https://c2rsetup.officeapps.live.com/c2r/download.aspx", true)]
        [InlineData("https://www.microsoft.com/software-download/windows11", true)]
        [InlineData("http://software.download.prss.microsoft.com/insecure.iso", false)] // Rechaza HTTP no cifrado
        [InlineData("https://evil-microsoft.com/fake.iso", false)]                       // Rechaza dominio falso
        [InlineData("https://attacker.org/windows.iso", false)]                          // Rechaza host ajeno
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsOfficialMicrosoftDownloadUrl_ValidatesDomainAndHttps(string? url, bool expectedResult)
        {
            bool isOfficial = SecurityValidatorService.IsOfficialMicrosoftDownloadUrl(url);
            Assert.Equal(expectedResult, isOfficial);
        }

        // =========================================================================
        // REGLA 3: Rechazar URL final vacía o redirigida a otro dominio para ISO/IMG sin hash
        // =========================================================================

        [Fact]
        public void VerifyDownloadedFilePolicy_IsoWithEmptyFinalResponseUrl_IsBlocked()
        {
            string isoPath = CreateTempFile("test.iso", "Dummy ISO Content with enough padding");

            var (isTrusted, _, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: isoPath,
                packageName: "Windows 11",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: null,
                originalFileName: "Windows.iso",
                downloadUrl: "https://software.download.prss.microsoft.com/Win11.iso",
                finalResponseUrl: ""); // URL final vacía

            Assert.False(isTrusted);
            Assert.Contains("no se pudo registrar ni verificar la URL final", error, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void VerifyDownloadedFilePolicy_IsoRedirectedToUntrustedDomain_IsBlocked()
        {
            string isoPath = CreateTempFile("test.iso", "Dummy ISO Content with enough padding");

            var (isTrusted, _, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: isoPath,
                packageName: "Windows 11",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: null,
                originalFileName: "Windows.iso",
                downloadUrl: "https://software.download.prss.microsoft.com/Win11.iso",
                finalResponseUrl: "https://evil-server.net/fake.iso"); // Redirección externa

            Assert.False(isTrusted);
            Assert.Contains("abandonó el dominio seguro", error, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void VerifyDownloadedFilePolicy_IsoRedirectedToHttp_IsBlocked()
        {
            string isoPath = CreateTempFile("test.iso", "Dummy ISO Content");

            var (isTrusted, _, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: isoPath,
                packageName: "Windows 11",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: null,
                originalFileName: "Windows.iso",
                downloadUrl: "https://software.download.prss.microsoft.com/Win11.iso",
                finalResponseUrl: "http://software.download.prss.microsoft.com/Win11.iso"); // Degradado a HTTP

            Assert.False(isTrusted);
            Assert.Contains("HTTP no seguro", error, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void VerifyDownloadedFilePolicy_IsoOfficialMicrosoftHttpsBothUrls_IsAccepted()
        {
            string isoPath = CreateTempFile("test.iso", "Valid official ISO content");

            var (isTrusted, _, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: isoPath,
                packageName: "Windows 11",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: null,
                originalFileName: "Windows.iso",
                downloadUrl: "https://software.download.prss.microsoft.com/Win11.iso",
                finalResponseUrl: "https://software.download.prss.microsoft.com/Win11_24H2.iso");

            Assert.True(isTrusted);
            Assert.Empty(error);
        }

        // =========================================================================
        // REGLA 4: Rechazar ZIP/7z sin hash y ejecutables sin hash ni firma confiable
        // =========================================================================

        [Fact]
        public void VerifyDownloadedFilePolicy_ArchiveWithoutHash_IsStrictlyBlocked()
        {
            string zipPath = CreateTempFile("tool.zip", "PK dummy zip header content");

            var (isTrusted, computedHash, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: zipPath,
                packageName: "Herramienta Comprimida",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: "Vendor.App",
                originalFileName: "tool.zip");

            Assert.False(isTrusted);
            Assert.NotNull(computedHash);
            Assert.Contains("no admiten firmas digitales Authenticode y requieren obligatoriamente un hash SHA-256", error);
        }

        [Fact]
        public void VerifyDownloadedFilePolicy_UnsignedExeWithoutHash_IsBlocked()
        {
            // Ejecutable simulado sin firma Authenticode válida
            string exePath = CreateTempFile("unsigned.exe", "MZ dummy unsigned binary content");

            var (isTrusted, _, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: exePath,
                packageName: "Programa No Firmado",
                catalogSha256: null,
                manifestSha256: null,
                wingetId: "Vendor.App",
                originalFileName: "unsigned.exe");

            Assert.False(isTrusted);
            Assert.Contains("tampoco cuenta con una firma digital Authenticode confiable", error);
        }

        [Theory]
        [InlineData("Mozilla Corporation", "Mozilla.Firefox", "Firefox", true)]
        [InlineData("Google LLC", "Google.Chrome", "Google Chrome", true)]
        [InlineData("Alexander Roshal", "WinRAR.WinRAR", "WinRAR", true)]
        [InlineData("Igor Pavlov", "7zip.7zip", "7-Zip", true)]
        [InlineData("VideoLAN", "VideoLAN.VLC", "VLC media player", true)]
        [InlineData("AnyDesk Software GmbH", "AnyDesk.AnyDesk", "AnyDesk", true)]
        [InlineData("Attacker Signer Inc.", "Mozilla.Firefox", "Firefox", false)]
        [InlineData("Random Publisher LLC", "Google.Chrome", "Google Chrome", false)]
        [InlineData("", "Mozilla.Firefox", "Firefox", false)]
        public void DoesSignerMatchExpected_ValidatesPublisherAuthenticity(string signer, string wingetId, string packageName, bool expected)
        {
            bool matches = SecurityValidatorService.DoesSignerMatchExpected(signer, wingetId, packageName);
            Assert.Equal(expected, matches);
        }

        // =========================================================================
        // REGLA 5: Aceptar archivos cuyo hash coincida y rechazar los que no coincidan
        // =========================================================================

        [Fact]
        public void VerifyDownloadedFilePolicy_MatchingCatalogHash_IsAccepted()
        {
            string content = "Verified file content for NexusToolbox security testing";
            string filePath = CreateTempFile("test_file.bin", content);

            string expectedHash = SecurityValidatorService.ComputeFileSha256(filePath);

            var (isTrusted, computedHash, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: filePath,
                packageName: "MiHerramienta",
                catalogSha256: expectedHash,
                manifestSha256: null,
                wingetId: "Vendor.Tool",
                originalFileName: "test_file.bin");

            Assert.True(isTrusted);
            Assert.Equal(expectedHash, computedHash);
            Assert.Empty(error);
        }

        [Fact]
        public void VerifyDownloadedFilePolicy_MismatchedHash_IsBlocked()
        {
            string content = "Tampered or modified content";
            string filePath = CreateTempFile("tampered_file.bin", content);

            string bogusExpectedHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

            var (isTrusted, computedHash, error) = SecurityValidatorService.VerifyDownloadedFilePolicy(
                filePath: filePath,
                packageName: "MiHerramienta",
                catalogSha256: bogusExpectedHash,
                manifestSha256: null,
                wingetId: "Vendor.Tool",
                originalFileName: "tampered_file.bin");

            Assert.False(isTrusted);
            Assert.NotNull(computedHash);
            Assert.Contains("no coincide con el hash SHA-256 esperado", error);
        }
    }
}
