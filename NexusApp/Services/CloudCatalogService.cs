using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NexusTools.Models;

namespace NexusTools.Services
{
    public static class CloudCatalogService
    {
        private const string CatalogFileName = "cloud_catalog.json";

        public static string CatalogPath => Path.Combine(PortableManager.PortableDirectory, CatalogFileName);

        public static List<CloudPackageItem> LoadCatalog()
        {
            var defaults = GetDefaultPackages();
            try
            {
                if (File.Exists(CatalogPath))
                {
                    string json = File.ReadAllText(CatalogPath, System.Text.Encoding.UTF8);
                    var list = JsonSerializer.Deserialize<List<CloudPackageItem>>(json);
                    if (list != null && list.Count > 0)
                    {
                        foreach (var pkg in list)
                        {
                            pkg.FileName = SecurityValidatorService.SanitizeFileName(pkg.FileName, pkg.Id);
                            if (!string.IsNullOrWhiteSpace(pkg.DirectUrl) && !SecurityValidatorService.IsValidHttpUrl(pkg.DirectUrl))
                            {
                                AppLogger.Warn("CloudCatalogService", $"URL inválida ignorada en paquete '{pkg.Name}': {pkg.DirectUrl}");
                                pkg.DirectUrl = null;
                            }
                            if (!string.IsNullOrWhiteSpace(pkg.WingetId) && !SecurityValidatorService.IsValidWingetId(pkg.WingetId))
                            {
                                AppLogger.Warn("CloudCatalogService", $"WingetId inválido ignorado en paquete '{pkg.Name}': {pkg.WingetId}");
                                pkg.WingetId = null;
                            }
                            if (!string.IsNullOrWhiteSpace(pkg.Sha256) && !SecurityValidatorService.IsValidSha256List(pkg.Sha256))
                            {
                                AppLogger.Warn("CloudCatalogService", $"SHA-256 con formato inválido ignorado en paquete '{pkg.Name}'");
                                pkg.Sha256 = null;
                            }
                        }

                        var existingIds = new HashSet<string>(list.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
                        bool updated = false;
                        foreach (var d in defaults)
                        {
                            if (!existingIds.Contains(d.Id))
                            {
                                list.Add(d);
                                updated = true;
                            }
                        }
                        if (updated)
                        {
                            SaveCatalog(list);
                        }
                        return list;
                    }
                }
            }
            catch { }

            try
            {
                SaveCatalog(defaults);
            }
            catch { }

            return defaults;
        }

        public static (bool Success, string? ErrorMessage) SaveCatalog(List<CloudPackageItem> packages)
        {
            try
            {
                PortableManager.EnsurePortableDirectory();
                string json = JsonSerializer.Serialize(packages, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(CatalogPath, json, System.Text.Encoding.UTF8);
                return (true, null);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static List<CloudPackageItem> GetDefaultPackages()
        {
            try
            {
                // 1. Intentar cargar desde el recurso incrustado cloud_catalog_default.json
                var uri = new Uri("pack://application:,,,/cloud_catalog_default.json", UriKind.Absolute);
                var sri = System.Windows.Application.GetResourceStream(uri);
                if (sri != null)
                {
                    using var reader = new StreamReader(sri.Stream);
                    string json = reader.ReadToEnd();
                    var list = JsonSerializer.Deserialize<List<CloudPackageItem>>(json);
                    if (list != null && list.Count > 0) return list;
                }
            }
            catch { }

            try
            {
                // 2. Intentar cargar desde archivo local en el directorio base
                string localDefault = Path.Combine(PortableManager.BaseDirectory, "cloud_catalog_default.json");
                if (File.Exists(localDefault))
                {
                    string json = File.ReadAllText(localDefault, System.Text.Encoding.UTF8);
                    var list = JsonSerializer.Deserialize<List<CloudPackageItem>>(json);
                    if (list != null && list.Count > 0) return list;
                }
            }
            catch { }

            return new List<CloudPackageItem>
            {
                // --- NAVEGADORES ---
                new CloudPackageItem
                {
                    Id = "google-chrome",
                    Name = "Google Chrome",
                    Category = "Navegadores",
                    Description = "El navegador web más popular, rápido y sincronizado con cuenta Google.",
                    WingetId = "Google.Chrome",
                    DirectUrl = "https://dl.google.com/chrome/install/standalone/service/ChromeSetup.exe",
                    FileName = "ChromeSetup.exe",
                    IconSymbol = "Globe24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "mozilla-firefox",
                    Name = "Mozilla Firefox",
                    Category = "Navegadores",
                    Description = "Navegador de código abierto centrado en la privacidad y personalización.",
                    WingetId = "Mozilla.Firefox",
                    DirectUrl = "https://download.mozilla.org/?product=firefox-latest-ssl&os=win64&lang=es-ES",
                    FileName = "FirefoxSetup.exe",
                    IconSymbol = "Globe24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "brave-browser",
                    Name = "Brave Browser",
                    Category = "Navegadores",
                    Description = "Navegador ultrarrápido con bloqueo nativo de anuncios y rastreadores.",
                    WingetId = "Brave.Brave",
                    DirectUrl = "https://laptop-updates.brave.com/latest/winx64",
                    FileName = "BraveBrowserSetup.exe",
                    IconSymbol = "Shield24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "opera",
                    Name = "Opera",
                    Category = "Navegadores",
                    Description = "Navegador web rápido y seguro con IA Aria integrada, bloqueador de publicidad y VPN gratuita.",
                    WingetId = "Opera.Opera",
                    DirectUrl = "https://net.geo.opera.com/opera/stable/windows",
                    FileName = "OperaSetup.exe",
                    IconSymbol = "Globe24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "opera-gx",
                    Name = "Opera GX",
                    Category = "Navegadores",
                    Description = "El navegador para gamers con limitadores de CPU, RAM y red, temas personalizados y mods.",
                    WingetId = "Opera.OperaGX",
                    DirectUrl = "https://net.geo.opera.com/opera_gx/stable/windows",
                    FileName = "OperaGXSetup.exe",
                    IconSymbol = "Games24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "opera-air",
                    Name = "Opera Air",
                    Category = "Navegadores",
                    Description = "Navegador enfocado en productividad y bienestar mental con sonidos binaurales y diseño minimalista.",
                    WingetId = "Opera.OperaAir",
                    DirectUrl = "https://net.geo.opera.com/opera_air/stable/windows",
                    FileName = "OperaAirSetup.exe",
                    IconSymbol = "Globe24",
                    IsEssential = false
                },

                // --- UTILIDADES & COMPRESIÓN ---
                new CloudPackageItem
                {
                    Id = "7zip",
                    Name = "7-Zip",
                    Category = "Utilidades",
                    Description = "Compresor de archivos de alto ratio con soporte 7z, ZIP, RAR, TAR y más.",
                    WingetId = "7zip.7zip",
                    DirectUrl = "https://www.7-zip.org/a/7z2408-x64.exe",
                    FileName = "7z-x64.exe",
                    IconSymbol = "FolderZip24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "winrar",
                    Name = "WinRAR",
                    Category = "Utilidades",
                    Description = "El clásico gestor y compresor de archivos RAR y ZIP para Windows.",
                    WingetId = "RARLab.WinRAR",
                    DirectUrl = "https://www.rarlab.com/rar/winrar-x64-701es.exe",
                    FileName = "winrar-x64.exe",
                    IconSymbol = "FolderZip24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "voidtools-everything",
                    Name = "Everything (Búsqueda Instantánea)",
                    Category = "Utilidades",
                    Description = "Motor de búsqueda de archivos a velocidad luz en sistemas NTFS.",
                    WingetId = "voidtools.Everything",
                    DirectUrl = "https://www.voidtools.com/Everything-1.4.1.1026.x64.zip",
                    FileName = "Everything.zip",
                    IconSymbol = "Search24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "rufus",
                    Name = "Rufus",
                    Category = "Utilidades",
                    Description = "Crea unidades USB de arranque para Windows, Linux y diagnósticos.",
                    WingetId = "Rufus.Rufus",
                    DirectUrl = "https://github.com/pbatard/rufus/releases/download/v4.7/rufus-4.7.exe",
                    FileName = "Rufus.exe",
                    IconSymbol = "UsbPlug24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "notepad-plus-plus",
                    Name = "Notepad++",
                    Category = "Utilidades",
                    Description = "Editor de código y texto ligero, rápido y con pestañas múltiples.",
                    WingetId = "Notepad++.Notepad++",
                    DirectUrl = "https://github.com/notepad-plus-plus/notepad-plus-plus/releases/download/v8.6.9/npp.8.6.9.Installer.x64.exe",
                    FileName = "npp_setup.exe",
                    IconSymbol = "DocumentEdit24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "microsoft-powertoys",
                    Name = "Microsoft PowerToys",
                    Category = "Utilidades",
                    Description = "Colección de herramientas de productividad avanzada de Microsoft para Windows.",
                    WingetId = "Microsoft.PowerToys",
                    DirectUrl = "https://github.com/microsoft/PowerToys/releases/download/v0.84.0/PowerToysUserSetup-0.84.0-x64.exe",
                    FileName = "PowerToysSetup.exe",
                    IconSymbol = "Wrench24",
                    IsEssential = false
                },

                // --- MANTENIMIENTO & DIAGNÓSTICO ---
                new CloudPackageItem
                {
                    Id = "crystaldiskinfo",
                    Name = "CrystalDiskInfo",
                    Category = "Mantenimiento",
                    Description = "Diagnóstico y salud S.M.A.R.T. de discos duros y SSDs.",
                    WingetId = "CrystalDewWorld.CrystalDiskInfo",
                    DirectUrl = "https://downloads.sourceforge.net/crystaldiskinfo/CrystalDiskInfo9_4_4.zip",
                    FileName = "CrystalDiskInfo.zip",
                    IconSymbol = "Pulse24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "hwmonitor",
                    Name = "HWMonitor",
                    Category = "Mantenimiento",
                    Description = "Monitoreo de voltajes, temperaturas y ventiladores en tiempo real.",
                    WingetId = "CPUID.HWMonitor",
                    DirectUrl = "https://download.cpuid.com/hwmonitor/hwmonitor_1.54.exe",
                    FileName = "HWMonitor_setup.exe",
                    IconSymbol = "Gauge24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "cpuz",
                    Name = "CPU-Z",
                    Category = "Mantenimiento",
                    Description = "Información detallada del procesador, placa base, memoria RAM y GPU.",
                    WingetId = "CPUID.CPU-Z",
                    DirectUrl = "https://download.cpuid.com/cpu-z/cpu-z_2.10-en.exe",
                    FileName = "cpu-z_setup.exe",
                    IconSymbol = "DeveloperBoard24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "geek-uninstaller",
                    Name = "Geek Uninstaller",
                    Category = "Mantenimiento",
                    Description = "Desinstalador rápido con limpieza profunda de rastros y registros.",
                    WingetId = "ThomasK.GeekUninstaller",
                    DirectUrl = "https://geekuninstaller.com/geek.zip",
                    FileName = "geek.zip",
                    IconSymbol = "Delete24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "bleachbit",
                    Name = "BleachBit",
                    Category = "Mantenimiento",
                    Description = "Limpieza de espacio en disco, archivos temporales y privacidad.",
                    WingetId = "BleachBit.BleachBit",
                    DirectUrl = "https://download.bleachbit.org/BleachBit-4.6.0-setup.exe",
                    FileName = "BleachBit-setup.exe",
                    IconSymbol = "Broom24",
                    IsEssential = false
                },

                // --- MULTIMEDIA ---
                new CloudPackageItem
                {
                    Id = "vlc",
                    Name = "VLC Media Player",
                    Category = "Multimedia",
                    Description = "El reproductor multimedia universal de audio y vídeo sin necesidad de códecs.",
                    WingetId = "VideoLAN.VLC",
                    DirectUrl = "https://get.videolan.org/vlc/3.0.21/win64/vlc-3.0.21-win64.exe",
                    FileName = "vlc-win64.exe",
                    IconSymbol = "PlayCircle24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "klite-codecs",
                    Name = "K-Lite Codec Pack (Mega)",
                    Category = "Multimedia",
                    Description = "Paquete completo de códecs y reproductor MPC-HC para todos los formatos de video.",
                    WingetId = "CodecGuide.K-LiteCodecPack.Mega",
                    DirectUrl = null,
                    FileName = "K-Lite_Codec_Pack.exe",
                    IconSymbol = "VideoClip24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "obs-studio",
                    Name = "OBS Studio",
                    Category = "Multimedia",
                    Description = "Grabación de pantalla y streaming en vivo para creadores y técnicos.",
                    WingetId = "OBSProject.OBSStudio",
                    DirectUrl = null,
                    FileName = "OBS-Studio-Setup.exe",
                    IconSymbol = "Record24",
                    IsEssential = false
                },

                // --- SEGURIDAD & REMOTO ---
                new CloudPackageItem
                {
                    Id = "anydesk",
                    Name = "AnyDesk",
                    Category = "Seguridad & Red",
                    Description = "Software de escritorio remoto ultrarrápido y portátil para soporte técnico.",
                    WingetId = "AnyDeskSoftwareGmbH.AnyDesk",
                    DirectUrl = "https://download.anydesk.com/AnyDesk.exe",
                    FileName = "AnyDesk.exe",
                    IconSymbol = "ShareScreenPerson24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "rustdesk",
                    Name = "RustDesk",
                    Category = "Seguridad & Red",
                    Description = "Alternativa de escritorio remoto de código abierto, segura y sin licencias comerciales.",
                    WingetId = "RustDesk.RustDesk",
                    DirectUrl = "https://github.com/rustdesk/rustdesk/releases/download/1.3.1/rustdesk-1.3.1-x86_64.exe",
                    FileName = "RustDesk.exe",
                    IconSymbol = "ShareScreenPerson24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "teamviewer",
                    Name = "TeamViewer",
                    Category = "Seguridad & Red",
                    Description = "Acceso y control remoto para soporte y reuniones a distancia.",
                    WingetId = "TeamViewer.TeamViewer",
                    DirectUrl = null,
                    FileName = "TeamViewer_Setup.exe",
                    IconSymbol = "ShareScreenPerson24",
                    IsEssential = false
                },

                // --- OFIMÁTICA & PDF ---
                new CloudPackageItem
                {
                    Id = "sumatra-pdf",
                    Name = "Sumatra PDF",
                    Category = "Ofimática",
                    Description = "Lector de PDF, EPUB y MOBI ultra liviano y rápido.",
                    WingetId = "SumatraPDF.SumatraPDF",
                    DirectUrl = "https://www.sumatrapdfreader.org/dl/SumatraPDF-3.5.2-64-install.exe",
                    FileName = "SumatraPDF-installer.exe",
                    IconSymbol = "DocumentPdf24",
                    IsEssential = true
                },
                new CloudPackageItem
                {
                    Id = "adobe-reader",
                    Name = "Adobe Acrobat Reader",
                    Category = "Ofimática",
                    Description = "El visor de documentos PDF oficial de Adobe para formularios y firmas.",
                    WingetId = "Adobe.Acrobat.Reader.64-bit",
                    DirectUrl = null,
                    FileName = "AcroRdrSetup.exe",
                    IconSymbol = "DocumentPdf24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "libreoffice",
                    Name = "LibreOffice",
                    Category = "Ofimática",
                    Description = "Suite ofimática completa de código abierto (Writer, Calc, Impress).",
                    WingetId = "TheDocumentFoundation.LibreOffice",
                    DirectUrl = null,
                    FileName = "LibreOffice_Setup.msi",
                    IconSymbol = "DocumentTable24",
                    IsEssential = false
                },

                // --- DESARROLLO & TERMINAL ---
                new CloudPackageItem
                {
                    Id = "vscode",
                    Name = "Visual Studio Code",
                    Category = "Desarrollo",
                    Description = "El editor de código fuente moderno y multiplataforma de Microsoft.",
                    WingetId = "Microsoft.VisualStudioCode",
                    DirectUrl = "https://update.code.visualstudio.com/latest/win32-x64-user/stable",
                    FileName = "VSCodeSetup.exe",
                    IconSymbol = "Code24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "git",
                    Name = "Git for Windows",
                    Category = "Desarrollo",
                    Description = "Sistema de control de versiones distribuido con Git Bash incluido.",
                    WingetId = "Git.Git",
                    DirectUrl = "https://github.com/git-for-windows/git/releases/download/v2.46.0.windows.1/Git-2.46.0-64-bit.exe",
                    FileName = "Git-Setup.exe",
                    IconSymbol = "BranchFork24",
                    IsEssential = false
                },
                new CloudPackageItem
                {
                    Id = "windows-terminal",
                    Name = "Windows Terminal",
                    Category = "Desarrollo",
                    Description = "Terminal moderna para PowerShell, CMD y WSL con pestañas.",
                    WingetId = "Microsoft.WindowsTerminal",
                    DirectUrl = null,
                    FileName = "WindowsTerminal.msixbundle",
                    IconSymbol = "WindowConsole20",
                    IsEssential = false
                }
            };
        }
    }
}
