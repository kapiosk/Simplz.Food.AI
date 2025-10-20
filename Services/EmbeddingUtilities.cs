using System.Text.Json;

namespace Simplz.Food.AI.Services;

internal static class EmbeddingUtilities
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.General)
    {
        WriteIndented = false
    };

    public static byte[] ToBlob(IReadOnlyList<float> values)
    {
        var array = values is float[] buffer ? buffer : values.ToArray();
        var bytes = new byte[array.Length * sizeof(float)];
        Buffer.BlockCopy(array, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static string ToJson(IReadOnlyList<float> values)
    {
        return JsonSerializer.Serialize(values, SerializerOptions);
    }
}
