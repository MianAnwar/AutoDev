using System.Text.Json;

namespace AutoDev.Evals.Bench;

/// <summary>
/// Loads bench items from a directory of JSON files. Evals use only synthetic or certified de-identified data
/// (spec Sections 7.7 and 9.2), so any other data class fails the load.
/// </summary>
public static class BenchLoader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllowedDataClasses = ["synthetic", "certified-deidentified"];

    /// <summary>Every item in <paramref name="directory"/>, ordered by ID.</summary>
    public static IReadOnlyList<BenchItem> Load(string directory) =>
        Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal).Select(Read).OrderBy(i => i.Id, StringComparer.Ordinal).ToList();

    private static BenchItem Read(string file)
    {
        BenchItem item = JsonSerializer.Deserialize<BenchItem>(File.ReadAllText(file), Json) ?? throw new InvalidDataException($"{file} is empty");
        if (!AllowedDataClasses.Contains(item.DataClass, StringComparer.Ordinal))
            throw new InvalidDataException($"{Path.GetFileName(file)}: data class {item.DataClass} is not allowed in evals");
        if (item.BaseSha.Length < 7 || item.Gold is null) throw new InvalidDataException($"{Path.GetFileName(file)}: base SHA and gold are required");
        return item;
    }
}
