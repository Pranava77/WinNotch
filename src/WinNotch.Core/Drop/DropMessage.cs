using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinNotch.Core.Drop;

public sealed record DropFile([property: JsonPropertyName("path")] string Path, [property: JsonPropertyName("size")] long Size);

/// <summary>Every field that a message can have. See PROTOCOL.md for which goes with what.</summary>
public sealed record DropMessage
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    [JsonPropertyName("t")] public string Type { get; init; } = "";
    [JsonPropertyName("id")] public uint? Id { get; init; }
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("files")] public List<DropFile>? Files { get; init; }
    [JsonPropertyName("reason")] public string? Reason { get; init; }

    /// <summary>What a "control" or "clipboard" message says.</summary>
    [JsonPropertyName("state")] public string? State { get; init; }
    [JsonPropertyName("at")] public double? At { get; init; }

    /// <summary>Copied text, in a "clip" message.</summary>
    [JsonPropertyName("text")] public string? Text { get; init; }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Options);

    public static DropMessage Parse(ReadOnlySpan<byte> bytes)
    {
        try { return JsonSerializer.Deserialize<DropMessage>(bytes, Options) ?? throw new DropProtocolException("Empty message"); }
        catch (JsonException) { throw new DropProtocolException("Not a message"); }
    }
}
