using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TomeMammet;

/// <summary>Saves and loads <see cref="GearData"/> as JSON, so the tests can run without the game installed.</summary>
public static class Snapshot
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(GearData d, string path) => File.WriteAllText(path, JsonSerializer.Serialize(d, Options));

    public static GearData Load(string path) => JsonSerializer.Deserialize<GearData>(File.ReadAllText(path), Options)!;
}
