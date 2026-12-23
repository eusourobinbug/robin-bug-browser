using System.Text.Json;
using System.Text.Json.Serialization;

namespace RobinBug.Core;

/// <summary>Leitura/gravação de JSON com gravação atômica (arquivo temporário + troca).</summary>
public static class JsonFile
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly object Gate = new();

    public static T? Load<T>(string path) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(text, Options);
        }
        catch
        {
            // Arquivo corrompido: tenta o backup da última gravação boa.
            try
            {
                var bak = path + ".bak";
                if (File.Exists(bak)) return JsonSerializer.Deserialize<T>(File.ReadAllText(bak), Options);
            }
            catch { }
            return null;
        }
    }

    public static void Save<T>(string path, T value)
    {
        var json = JsonSerializer.Serialize(value, Options);
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(path))
            {
                File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmp, path);
            }
        }
    }
}
