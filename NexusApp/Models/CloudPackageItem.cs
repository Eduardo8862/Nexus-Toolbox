using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace NexusTools.Models
{
    public class CloudPackageItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _status = "Listo";
        private double _progress;
        private bool _isBusy;

        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        [JsonPropertyName("category")]
        public string Category { get; set; } = "General";

        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        [JsonPropertyName("wingetId")]
        public string? WingetId { get; set; }

        [JsonPropertyName("directUrl")]
        public string? DirectUrl { get; set; }

        [JsonPropertyName("fileName")]
        public string? FileName { get; set; }

        [JsonPropertyName("iconSymbol")]
        public string IconSymbol { get; set; } = "AppGeneric24";

        [JsonPropertyName("isEssential")]
        public bool IsEssential { get; set; }

        [JsonPropertyName("isPortable")]
        public bool IsPortable { get; set; }

        [JsonPropertyName("customLogoBase64")]
        public string? CustomLogoBase64 { get; set; }

        [JsonPropertyName("sha256")]
        public string? Sha256 { get; set; }

        [JsonIgnore]
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonIgnore]
        public string Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonIgnore]
        public double Progress
        {
            get => _progress;
            set
            {
                if (Math.Abs(_progress - value) > 0.001)
                {
                    _progress = value;
                    OnPropertyChanged();
                }
            }
        }

        [JsonIgnore]
        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (_isBusy != value)
                {
                    _isBusy = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _errorMessage;
        [JsonIgnore]
        public string? ErrorMessage
        {
            get => _errorMessage;
            set
            {
                if (_errorMessage != value)
                {
                    _errorMessage = value;
                    OnPropertyChanged();
                }
            }
        }

        private string? _statusDetail;
        [JsonIgnore]
        public string? StatusDetail
        {
            get => _statusDetail;
            set
            {
                if (_statusDetail != value)
                {
                    _statusDetail = value;
                    OnPropertyChanged();
                }
            }
        }

        private System.Windows.Media.ImageSource? _displayLogo;

        [JsonIgnore]
        public System.Windows.Media.ImageSource? DisplayLogo
        {
            get => _displayLogo;
            set
            {
                if (_displayLogo != value)
                {
                    _displayLogo = value;
                    OnPropertyChanged();
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
