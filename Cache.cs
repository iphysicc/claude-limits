using System.Text.Json;

namespace ClaudeLimits;

/// <summary>The last good answer, kept on disk so a restart shows numbers at once instead of asking again.</summary>
public static class Cache
{
    public static readonly string Dir = Directory.CreateDirectory(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeLimits")).FullName;
    static readonly string FilePath = Path.Combine(Dir, "last-usage.json");

    public static UsageSnapshot? Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<UsageSnapshot>(File.ReadAllText(FilePath)) : null; }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException) { return null; }
    }

    public static void Save(UsageSnapshot s)
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(s)); }
        catch (IOException) { }
    }
}
