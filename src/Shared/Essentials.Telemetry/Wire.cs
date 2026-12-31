using System.Text.Json;
using System.Text.Json.Serialization;

namespace Essentials.Telemetry;

/// <summary>What the app wants the helper to read. These two switches are all the helper can be told.</summary>
public sealed record HelperCommand(bool Frames, bool Sensors);

public sealed record HelperMessage
{
    /// <summary>The helper's clock in milliseconds. Set when frame reading is on, even with no frames.</summary>
    public double? Now { get; init; }
    public FrameBatch[]? Frames { get; init; }
    public SensorReading[]? Sensors { get; init; }

    /// <summary>True when the PawnIO driver answered.</summary>
    public bool? Driver { get; init; }
    public string? FrameProblem { get; init; }
    public string? SensorProblem { get; init; }

    /// <summary>Details for the log, not for the person.</summary>
    public string? LogText { get; init; }
}

/// <summary>One message is one line of JSON.</summary>
public static class Wire
{
    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Write<T>(T message) => JsonSerializer.Serialize(message, Options);

    public static T? Read<T>(string line) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(line, Options); }
        catch (JsonException) { return null; }
    }
}
