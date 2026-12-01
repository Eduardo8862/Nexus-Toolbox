using System.Text.Json.Serialization;

namespace NexusTools.Models
{
    public class CategoryInfo
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("icon")]
        public string? Icon { get; set; }

        public CategoryInfo() { }

        public CategoryInfo(string name, string? icon = null)
        {
            Name = name;
            Icon = icon;
        }
    }
}
