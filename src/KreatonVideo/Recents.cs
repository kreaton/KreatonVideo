using System.Text.Json;

namespace KreatonVideo;

/// <summary>The projects that were opened or saved last, newest first.</summary>
public static class Recents
{
    const int Most = 10;

    public static string FilePath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KreatonVideo", "recent.json");

    public static event Action? Changed;

    public static IReadOnlyList<string> List()
    {
        try { return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    public static void Add(string path) => Write([Path.GetFullPath(path), .. Without(path)]);
    public static void Remove(string path) => Write(Without(path));
    public static void Clear() => Write([]);

    static IEnumerable<string> Without(string path) => List().Where(p => !string.Equals(p, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));

    static void Write(IEnumerable<string> paths)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(paths.Take(Most)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
        Changed?.Invoke();
    }
}
