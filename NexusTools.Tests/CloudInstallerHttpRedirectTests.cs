using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NexusTools.Models;
using NexusTools.Services;
using Xunit;

namespace NexusTools.Tests
{
    public class CloudInstallerHttpRedirectTests : IDisposable
    {
        private readonly string _testDir;
        private readonly HttpClient _originalHttpClient;

        public CloudInstallerHttpRedirectTests()
        {
            _testDir = Path.Combine(Path.GetTempPath(), "NexusInstallerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_testDir);
            _originalHttpClient = CloudInstallerService.HttpClientInstance;
        }

        public void Dispose()
        {
            CloudInstallerService.HttpClientInstance = _originalHttpClient;
            try
            {
                if (Directory.Exists(_testDir))
                {
                    Directory.Delete(_testDir, true);
                }
            }
            catch { }
        }

        /// <summary>
        /// Stream simulado de ISO 9660 con tamaño > 500 MB y descriptor 'CD001' sin asignar memoria RAM real.
        /// Permite probar la validación binaria de disco y el flujo completo de descarga hasta la política de seguridad.
        /// </summary>
        private class DummyIsoStream : Stream
        {
            private readonly long _length = 501L * 1024 * 1024; // 501 MB
            private long _position = 0;

            public override bool CanRead => true;
            public override bool CanSeek => true;
            public override bool CanWrite => false;
            public override long Length => _length;
            public override long Position { get => _position; set => _position = value; }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (_position >= _length) return 0;
                int toRead = (int)Math.Min(count, _length - _position);
                Array.Clear(buffer, offset, toRead);

                // Inyectar descriptor estándar de volumen ISO 9660 'CD001' en el sector 16 (offset 32769)
                long start = _position;
                long end = _position + toRead;
                long isoHeaderOffset = 32768 + 1;
                if (start <= isoHeaderOffset && end >= isoHeaderOffset + 5)
                {
                    int bufIdx = (int)(offset + (isoHeaderOffset - start));
                    byte[] cd001 = Encoding.ASCII.GetBytes("CD001");
                    Array.Copy(cd001, 0, buffer, bufIdx, 5);
                }

                _position += toRead;
                return toRead;
            }

            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => _position = offset;
            public override void SetLength(long value) { }
            public override void Write(byte[] buffer, int offset, int count) { }
        }

        private class MockRedirectHttpMessageHandler : HttpMessageHandler
        {
            private readonly Uri _finalRedirectUri;
            private readonly Func<HttpContent> _contentFactory;

            public MockRedirectHttpMessageHandler(string finalRedirectUri, Func<HttpContent> contentFactory)
            {
                _finalRedirectUri = new Uri(finalRedirectUri);
                _contentFactory = contentFactory;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    // Simulamos que tras seguir redirecciones HTTP 301/302, la petición finalizó en _finalRedirectUri
                    RequestMessage = new HttpRequestMessage(HttpMethod.Get, _finalRedirectUri),
                    Content = _contentFactory()
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                return Task.FromResult(response);
            }
        }

        [Fact]
        public async Task DownloadToUsbAsync_HttpRedirectsToUntrustedDomain_CapturesFinalUrlAndBlocks()
        {
            // 1. Paquete ISO cuya URL inicial parece de Microsoft pero redirige a un servidor malicioso
            var package = new CloudPackageItem
            {
                Id = "test_windows_iso",
                Name = "Windows Test ISO",
                Category = "Sistemas Operativos",
                DirectUrl = "https://software.download.prss.microsoft.com/start_download.iso",
                FileName = "WindowsTest.iso",
                Sha256 = null // Sin hash explícito: depende de la verificación de origen oficial de Microsoft
            };

            string evilRedirectTarget = "https://evil-untrusted-server.com/malicious.iso";
            var mockHandler = new MockRedirectHttpMessageHandler(
                evilRedirectTarget,
                () => new StreamContent(new DummyIsoStream()));

            CloudInstallerService.HttpClientInstance = new HttpClient(mockHandler);

            // 2. Ejecutar la descarga en CloudInstallerService
            var (success, message, destPath) = await CloudInstallerService.DownloadToUsbAsync(
                package,
                progress: null,
                ct: CancellationToken.None);

            // 3. Afirmaciones
            Assert.False(success);
            Assert.Null(destPath);
            Assert.Contains("abandonó el dominio seguro de Microsoft", message);
            Assert.Contains("evil-untrusted-server.com", message);

            // Asegurar que el archivo descargado fue purgado de disco al fallar la política
            string expectedFinalFile = Path.Combine(PortableManager.BaseDirectory, "PortableApps", "Sistemas Operativos", package.FileName);
            Assert.False(File.Exists(expectedFinalFile));
        }

        [Fact]
        public async Task DownloadToUsbAsync_HttpPayloadSha256Mismatch_RejectsAndDeletesFile()
        {
            var package = new CloudPackageItem
            {
                Id = "test_tool_hash",
                Name = "Tool With Hash",
                Category = "General",
                DirectUrl = "https://example.com/tool.exe",
                FileName = "tool.exe",
                Sha256 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" // Hash esperado intencionalmente incorrecto
            };

            // Payload ejecutable válido de Windows (encabezado MZ + tamaño > 512 bytes)
            byte[] validPeBytes = new byte[1024];
            validPeBytes[0] = 0x4D; // M
            validPeBytes[1] = 0x5A; // Z
            Encoding.UTF8.GetBytes("Test executable payload content").CopyTo(validPeBytes, 2);

            var mockHandler = new MockRedirectHttpMessageHandler(
                "https://example.com/tool.exe",
                () => new ByteArrayContent(validPeBytes));

            CloudInstallerService.HttpClientInstance = new HttpClient(mockHandler);

            var (success, message, destPath) = await CloudInstallerService.DownloadToUsbAsync(
                package,
                progress: null,
                ct: CancellationToken.None);

            Assert.False(success);
            Assert.Null(destPath);
            Assert.Contains("no coincide con el hash SHA-256 esperado", message);

            string expectedFinalFile = Path.Combine(PortableManager.BaseDirectory, "PortableApps", "General", package.FileName);
            Assert.False(File.Exists(expectedFinalFile));
        }
    }
}