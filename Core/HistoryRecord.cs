using System.Text.Json.Serialization;

namespace AnyPath.Core;

public sealed class HistoryRecord
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "file";
    [JsonPropertyName("timestamp")] public string Timestamp { get; set; } = "";
    [JsonPropertyName("card_paths")] public List<string>? CardPaths { get; set; }
    [JsonPropertyName("original_paths")] public List<string>? OriginalPaths { get; set; }
}
