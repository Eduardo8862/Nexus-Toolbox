using System;
using System.Collections.Generic;
using System.Linq;

namespace NexusTools.Services
{
    public class OfficeProduct
    {
        public string ProductId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string Family { get; set; } = "";
        public string IncludedApps { get; set; } = "";
        public bool SupportsOffline { get; set; } = true;
        public string Channel { get; set; } = "Current";

        public override string ToString() => $"{DisplayName} ({ProductId})";
    }

    public class OfficeLanguage
    {
        public string Code { get; set; } = "";
        public string DisplayName { get; set; } = "";

        public override string ToString() => DisplayName;
    }

    public class OfficeDownloadOption
    {
        public bool IsOffline { get; set; }
        public OfficeProduct Product { get; set; } = new();
        public OfficeLanguage Language { get; set; } = new();
        public string Architecture { get; set; } = "x64"; // x64, x86, o x32-x64
        public string DownloadUrl { get; set; } = "";
        public string FileName { get; set; } = "";
        public string EstimatedSize { get; set; } = "";
    }

    public static class OfficeDownloadService
    {
        public const string MicrosoftCdnBase = "https://officecdn.microsoft.com/pr/492350f6-3a01-4f97-b9c0-c7c6ddf67d60/media";
        public const string ClickToRunBase = "https://c2rsetup.officeapps.live.com/c2r/download.aspx";

        public static readonly List<string> Families = new()
        {
            "Microsoft 365 / Sub",
            "Office 2024",
            "Office 2021",
            "Office 2019",
            "Office 2016"
        };

        public static readonly List<OfficeLanguage> Languages = new()
        {
            new OfficeLanguage { Code = "es-es", DisplayName = "Español (España) [es-ES]" },
            new OfficeLanguage { Code = "es-mx", DisplayName = "Español (México / Latam) [es-MX]" },
            new OfficeLanguage { Code = "en-us", DisplayName = "Inglés (Estados Unidos) [en-US]" },
            new OfficeLanguage { Code = "pt-br", DisplayName = "Portugués (Brasil) [pt-BR]" },
            new OfficeLanguage { Code = "fr-fr", DisplayName = "Francés (Francia) [fr-FR]" },
            new OfficeLanguage { Code = "de-de", DisplayName = "Alemán (Alemania) [de-DE]" },
            new OfficeLanguage { Code = "it-it", DisplayName = "Italiano (Italia) [it-IT]" }
        };

        public static readonly List<OfficeProduct> Products = new()
        {
            // === MICROSOFT 365 / SUB ===
            new OfficeProduct
            {
                ProductId = "O365ProPlusRetail",
                DisplayName = "Microsoft 365 Apps for enterprise",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher, Teams, OneDrive",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "O365BusinessRetail",
                DisplayName = "Microsoft 365 Apps for business",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher, Teams, OneDrive",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "O365HomePremRetail",
                DisplayName = "Microsoft 365 Familia / Personal",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher, Teams, OneDrive",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "O365AppsBasicRetail",
                DisplayName = "Microsoft 365 Básico",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, OneNote, OneDrive",
                SupportsOffline = false
            },
            new OfficeProduct
            {
                ProductId = "O365EduCloudRetail",
                DisplayName = "Microsoft 365 Educación",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, OneNote, Teams, OneDrive",
                SupportsOffline = false
            },
            new OfficeProduct
            {
                ProductId = "O365SmallBusPremRetail",
                DisplayName = "Microsoft 365 Small Business",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher, Teams, OneDrive",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProjectProRetail",
                DisplayName = "Microsoft Project Professional",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Project Professional",
                SupportsOffline = false
            },
            new OfficeProduct
            {
                ProductId = "VisioProRetail",
                DisplayName = "Microsoft Visio Professional",
                Family = "Microsoft 365 / Sub",
                IncludedApps = "Visio Professional, OneDrive",
                SupportsOffline = false
            },

            // === OFFICE 2024 ===
            new OfficeProduct
            {
                ProductId = "ProPlus2024Retail",
                DisplayName = "Office Professional Plus 2024",
                Family = "Office 2024",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProPlus2024Volume",
                DisplayName = "Office LTSC Professional Plus 2024 (Volumen)",
                Family = "Office 2024",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access",
                SupportsOffline = true,
                Channel = "PerpetualVL2024"
            },
            new OfficeProduct
            {
                ProductId = "Standard2024Volume",
                DisplayName = "Office LTSC Standard 2024 (Volumen)",
                Family = "Office 2024",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote",
                SupportsOffline = true,
                Channel = "PerpetualVL2024"
            },
            new OfficeProduct
            {
                ProductId = "HomeBusiness2024Retail",
                DisplayName = "Office Hogar y Empresas 2024",
                Family = "Office 2024",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProjectPro2024Retail",
                DisplayName = "Project Professional 2024",
                Family = "Office 2024",
                IncludedApps = "Project Professional",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "VisioPro2024Retail",
                DisplayName = "Visio Professional 2024",
                Family = "Office 2024",
                IncludedApps = "Visio Professional",
                SupportsOffline = true
            },

            // === OFFICE 2021 ===
            new OfficeProduct
            {
                ProductId = "ProPlus2021Retail",
                DisplayName = "Office Professional Plus 2021",
                Family = "Office 2021",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProPlus2021Volume",
                DisplayName = "Office LTSC Professional Plus 2021 (Volumen)",
                Family = "Office 2021",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher",
                SupportsOffline = true,
                Channel = "PerpetualVL2021"
            },
            new OfficeProduct
            {
                ProductId = "Standard2021Volume",
                DisplayName = "Office LTSC Standard 2021 (Volumen)",
                Family = "Office 2021",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Publisher",
                SupportsOffline = true,
                Channel = "PerpetualVL2021"
            },
            new OfficeProduct
            {
                ProductId = "HomeBusiness2021Retail",
                DisplayName = "Office Hogar y Empresas 2021",
                Family = "Office 2021",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProjectPro2021Retail",
                DisplayName = "Project Professional 2021",
                Family = "Office 2021",
                IncludedApps = "Project Professional",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "VisioPro2021Retail",
                DisplayName = "Visio Professional 2021",
                Family = "Office 2021",
                IncludedApps = "Visio Professional",
                SupportsOffline = true
            },

            // === OFFICE 2019 ===
            new OfficeProduct
            {
                ProductId = "ProPlus2019Retail",
                DisplayName = "Office Professional Plus 2019",
                Family = "Office 2019",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProPlus2019Volume",
                DisplayName = "Office Professional Plus 2019 (Volumen)",
                Family = "Office 2019",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher",
                SupportsOffline = true,
                Channel = "Perpetual2019"
            },
            new OfficeProduct
            {
                ProductId = "Standard2019Volume",
                DisplayName = "Office Standard 2019 (Volumen)",
                Family = "Office 2019",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Publisher",
                SupportsOffline = true,
                Channel = "Perpetual2019"
            },
            new OfficeProduct
            {
                ProductId = "HomeBusiness2019Retail",
                DisplayName = "Office Hogar y Empresas 2019",
                Family = "Office 2019",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "ProjectPro2019Retail",
                DisplayName = "Project Professional 2019",
                Family = "Office 2019",
                IncludedApps = "Project Professional",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "VisioPro2019Retail",
                DisplayName = "Visio Professional 2019",
                Family = "Office 2019",
                IncludedApps = "Visio Professional",
                SupportsOffline = true
            },

            // === OFFICE 2016 ===
            new OfficeProduct
            {
                ProductId = "ProPlusRetail",
                DisplayName = "Office Professional Plus 2016",
                Family = "Office 2016",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Access, Publisher",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "StandardRetail",
                DisplayName = "Office Standard 2016",
                Family = "Office 2016",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote, Publisher",
                SupportsOffline = true
            },
            new OfficeProduct
            {
                ProductId = "HomeBusinessRetail",
                DisplayName = "Office Hogar y Empresas 2016",
                Family = "Office 2016",
                IncludedApps = "Word, Excel, PowerPoint, Outlook, OneNote",
                SupportsOffline = true
            }
        };

        public static List<OfficeProduct> GetProductsForFamily(string family)
        {
            return Products.Where(p => string.Equals(p.Family, family, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public static OfficeDownloadOption BuildDownloadOption(
            OfficeProduct product,
            OfficeLanguage language,
            bool isOffline,
            string architecture = "x64")
        {
            string arch = architecture.ToLowerInvariant().Contains("86") || architecture.Contains("32") ? "x86" : "x64";

            if (isOffline)
            {
                // Descarga de imagen .img oficial completa desde la CDN de Microsoft
                // Las imágenes .img contienen arquitecturas combinadas x32 y x64
                string url = $"{MicrosoftCdnBase}/{language.Code}/{product.ProductId}.img";
                string fileName = $"{product.ProductId}_{language.Code}.img";

                return new OfficeDownloadOption
                {
                    IsOffline = true,
                    Product = product,
                    Language = language,
                    Architecture = "x32-x64",
                    DownloadUrl = url,
                    FileName = fileName,
                    EstimatedSize = "~4.5 GB"
                };
            }
            else
            {
                // Instalador ligero Click-to-Run Web Setup oficial de Microsoft
                string url = $"{ClickToRunBase}?ProductreleaseID={product.ProductId}&platform={arch}&language={language.Code}&version=O16GA";
                string fileName = $"Setup_{product.ProductId}_{language.Code}_{arch}.exe";

                return new OfficeDownloadOption
                {
                    IsOffline = false,
                    Product = product,
                    Language = language,
                    Architecture = arch,
                    DownloadUrl = url,
                    FileName = fileName,
                    EstimatedSize = "~6.8 MB (instalador ligero)"
                };
            }
        }
    }
}
