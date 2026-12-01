using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;

using System.ComponentModel;
using System.Runtime.CompilerServices;
using NexusTools.Services;

namespace NexusTools.Models
{
    public class ToolItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private string _name = string.Empty;
        [JsonPropertyName("name")]
        public string Name
        {
            get => _name;
            set
            {
                if (_name != value)
                {
                    _name = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        private string _command = string.Empty;
        [JsonPropertyName("command")]
        public string Command
        {
            get => _command;
            set
            {
                if (_command != value)
                {
                    _command = value;
                    _fileExists = null;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsIso));
                    OnPropertyChanged(nameof(HasArchitecture));
                    OnPropertyChanged(nameof(DisplayArchitecture));
                    OnPropertyChanged(nameof(IsPowerShellScript));
                    OnPropertyChanged(nameof(IsBatchScript));
                    OnPropertyChanged(nameof(IsWebCommand));
                    OnPropertyChanged(nameof(IsWebOrPowerShell));
                    OnPropertyChanged(nameof(RequiresSecurityConfirmation));
                    OnPropertyChanged(nameof(DisplaySubtitle));
                    OnPropertyChanged(nameof(FileExists));
                    OnPropertyChanged(nameof(IsMissing));
                }
            }
        }

        [JsonPropertyName("icon")]
        public string Icon { get; set; } = "auto";

        private string _category = "";
        [JsonPropertyName("category")]
        public string Category
        {
            get => _category;
            set
            {
                if (_category != value)
                {
                    _category = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _description;
        [JsonPropertyName("description")]
        public string? Description
        {
            get => _description;
            set
            {
                if (_description != value)
                {
                    _description = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplaySubtitle));
                }
            }
        }

        private string? _architecture;
        [JsonPropertyName("architecture")]
        public string? Architecture
        {
            get => _architecture;
            set
            {
                if (_architecture != value)
                {
                    _architecture = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(DisplayArchitecture));
                    OnPropertyChanged(nameof(HasArchitecture));
                    OnPropertyChanged(nameof(IsDualArchitecture));
                    OnPropertyChanged(nameof(IsIncompatibleOnCurrentSystem));
                }
            }
        }

        private string? _command32;
        [JsonPropertyName("command32")]
        public string? Command32
        {
            get => _command32;
            set
            {
                if (_command32 != value)
                {
                    _command32 = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _ignoreUpdates;
        [JsonPropertyName("ignoreUpdates")]
        public bool IgnoreUpdates
        {
            get => _ignoreUpdates;
            set
            {
                if (_ignoreUpdates != value)
                {
                    _ignoreUpdates = value;
                    if (_ignoreUpdates && _hasUpdate)
                    {
                        _hasUpdate = false;
                        OnPropertyChanged(nameof(HasUpdate));
                    }
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ShowUpdateOrProgressBadge));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            }
        }

        private string? _companionTxtPath;
        [JsonPropertyName("companionTxtPath")]
        public string? CompanionTxtPath
        {
            get => _companionTxtPath;
            set
            {
                if (_companionTxtPath != value)
                {
                    _companionTxtPath = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _companionFolderPath;
        [JsonPropertyName("companionFolderPath")]
        public string? CompanionFolderPath
        {
            get => _companionFolderPath;
            set
            {
                if (_companionFolderPath != value)
                {
                    _companionFolderPath = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _hasCompanionTxt;
        [JsonIgnore]
        public bool HasCompanionTxt
        {
            get => _hasCompanionTxt;
            set
            {
                if (_hasCompanionTxt != value)
                {
                    _hasCompanionTxt = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _hasCompanionFolder;
        [JsonIgnore]
        public bool HasCompanionFolder
        {
            get => _hasCompanionFolder;
            set
            {
                if (_hasCompanionFolder != value)
                {
                    _hasCompanionFolder = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// Evalúa en disco si existen archivos .txt o carpetas complementarias para esta herramienta.
        /// Puede llamarse desde un hilo en segundo plano y luego actualizar las propiedades en memoria.
        /// </summary>
        public (bool HasTxt, bool HasFolder) CheckCompanionsOnDisk()
        {
            bool hasTxt = !string.IsNullOrWhiteSpace(CompanionService.GetCompanionTextFile(this));
            bool hasFolder = !string.IsNullOrWhiteSpace(CompanionService.GetCompanionFolder(this));
            return (hasTxt, hasFolder);
        }

        public void RefreshCompanionStatus()
        {
            var (hasTxt, hasFolder) = CheckCompanionsOnDisk();
            HasCompanionTxt = hasTxt;
            HasCompanionFolder = hasFolder;
        }

        // --- Propiedades en tiempo de ejecución (no se serializan) ---
        [JsonIgnore]
        public bool IsIso => !string.IsNullOrEmpty(Command) && 
            (Command.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) || Command.EndsWith(".img", StringComparison.OrdinalIgnoreCase));

        [JsonIgnore]
        public string DisplayArchitecture
        {
            get
            {
                if (IsIso)
                {
                    if (!string.IsNullOrWhiteSpace(Architecture) && (Architecture.StartsWith("ISO", StringComparison.OrdinalIgnoreCase) || Architecture.StartsWith("IMG", StringComparison.OrdinalIgnoreCase)))
                        return Architecture;
                    return "ISO / IMG";
                }
                if (string.Equals(Architecture, "Dual", StringComparison.OrdinalIgnoreCase))
                    return "x86 / x64";
                if (string.Equals(Architecture, "Universal", StringComparison.OrdinalIgnoreCase))
                    return "Universal";
                if (!string.IsNullOrWhiteSpace(Architecture))
                    return Architecture;
                return "";
            }
        }

        [JsonIgnore]
        public bool HasArchitecture => !string.IsNullOrWhiteSpace(Architecture) || IsIso;

        [JsonIgnore]
        public bool IsDualArchitecture => string.Equals(Architecture, "Dual", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsIncompatibleOnCurrentSystem =>
            !Environment.Is64BitOperatingSystem && (string.Equals(Architecture, "x64", StringComparison.OrdinalIgnoreCase) || string.Equals(Architecture, "ISO (x64)", StringComparison.OrdinalIgnoreCase));
        private ImageSource? _displayIcon;
        [JsonIgnore]
        public ImageSource? DisplayIcon
        {
            get => _displayIcon;
            set
            {
                if (_displayIcon != value)
                {
                    _displayIcon = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _localVersion;
        [JsonIgnore]
        public string? LocalVersion
        {
            get => _localVersion;
            set
            {
                if (_localVersion != value)
                {
                    _localVersion = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasVersionInfo));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            }
        }

        private string? _latestVersion;
        [JsonIgnore]
        public string? LatestVersion
        {
            get => _latestVersion;
            set
            {
                if (_latestVersion != value)
                {
                    _latestVersion = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasUpdate));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            }
        }

        private bool _hasUpdate;
        [JsonIgnore]
        public bool HasUpdate
        {
            get => _hasUpdate && !_ignoreUpdates;
            set
            {
                if (_hasUpdate != value)
                {
                    _hasUpdate = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ShowUpdateOrProgressBadge));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            }
        }

        private bool _isCheckingUpdate;
        [JsonIgnore]
        public bool IsCheckingUpdate
        {
            get => _isCheckingUpdate;
            set
            {
                if (_isCheckingUpdate != value)
                {
                    _isCheckingUpdate = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool _isUpdating;
        [JsonIgnore]
        public bool IsUpdating
        {
            get => _isUpdating;
            set
            {
                if (_isUpdating != value)
                {
                    _isUpdating = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(ShowUpdateOrProgressBadge));
                    OnPropertyChanged(nameof(UpdateBadgeText));
                }
            }
        }

        private double _updateProgress;
        [JsonIgnore]
        public double UpdateProgress
        {
            get => _updateProgress;
            set
            {
                if (Math.Abs(_updateProgress - value) > 0.05)
                {
                    _updateProgress = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(UpdateBadgeText));
                    OnPropertyChanged(nameof(UpdateProgressText));
                }
            }
        }

        private string _updateStatusText = "Pendiente";
        [JsonIgnore]
        public string UpdateStatusText
        {
            get => _updateStatusText;
            set
            {
                if (_updateStatusText != value)
                {
                    _updateStatusText = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonIgnore]
        public string UpdateProgressText => $"{_updateProgress:F0}%";

        [JsonIgnore]
        public bool ShowUpdateOrProgressBadge => HasUpdate || IsUpdating;

        [JsonIgnore]
        public bool HasVersionInfo => !string.IsNullOrWhiteSpace(LocalVersion);

        [JsonIgnore]
        public string UpdateBadgeText
        {
            get
            {
                if (IsUpdating)
                {
                    return UpdateProgress > 0 ? $"⏳ {UpdateProgress:F0}%" : "⏳ Descargando...";
                }
                if (HasUpdate && !string.IsNullOrWhiteSpace(LatestVersion))
                {
                    if (!string.IsNullOrWhiteSpace(LocalVersion))
                        return $"v{LocalVersion} ➜ v{LatestVersion}";
                    return $"v{LatestVersion} disponible";
                }
                if (!string.IsNullOrWhiteSpace(LocalVersion))
                    return $"v{LocalVersion}";
                return "";
            }
        }

        [JsonIgnore]
        public bool IsPowerShellScript => !string.IsNullOrEmpty(Command) && Command.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsBatchScript => !string.IsNullOrEmpty(Command) && 
            (Command.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) || Command.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase));

        [JsonIgnore]
        public bool IsWebCommand =>
            Command.Contains("irm ", StringComparison.OrdinalIgnoreCase) ||
            Command.Contains("iex ", StringComparison.OrdinalIgnoreCase) ||
            Command.Contains("curl ", StringComparison.OrdinalIgnoreCase) ||
            Command.Contains("wget ", StringComparison.OrdinalIgnoreCase);

        [JsonIgnore]
        public bool IsWebOrPowerShell => IsWebCommand;

        [JsonIgnore]
        public bool RequiresSecurityConfirmation => IsWebCommand || IsPowerShellScript || IsBatchScript;

        [JsonIgnore]
        public string DisplaySubtitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Description))
                    return Description;

                if (IsWebCommand)
                    return "⚡ PowerShell One-Liner";

                if (IsPowerShellScript)
                    return "📜 Script de PowerShell";

                if (IsBatchScript)
                    return "⚙️ Script Batch (.bat / .cmd)";

                if (IsIso)
                    return "💿 Imagen de disco (ISO / IMG)";

                return Command;
            }
        }

        private bool? _fileExists;

        [JsonIgnore]
        public bool FileExists
        {
            get => _fileExists ?? true;
            set
            {
                if (_fileExists != value)
                {
                    _fileExists = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(IsMissing));
                }
            }
        }

        [JsonIgnore]
        public bool IsMissing => !FileExists;

        public bool CheckFileExistsOnDisk()
        {
            if (IsWebCommand) return true;
            if (string.IsNullOrWhiteSpace(Command)) return false;

            string baseDir = PortableManager.BaseDirectory;
            string fullPath = Path.IsPathRooted(Command) ? Command : Path.Combine(baseDir, Command);
            if (Directory.Exists(fullPath) && !File.Exists(fullPath))
            {
                return ProcessRunner.FindExecutableInFolder(fullPath) != null;
            }
            return File.Exists(fullPath);
        }

        public bool RefreshFileExists()
        {
            bool exists = CheckFileExistsOnDisk();
            FileExists = exists;
            return exists;
        }
    }
}
