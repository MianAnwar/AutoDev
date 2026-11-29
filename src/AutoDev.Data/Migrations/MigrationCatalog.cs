using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Data.Migrations;

/// <summary>Loads the embedded migrations in version order.</summary>
public static class MigrationCatalog
{
    private const string Prefix = "AutoDev.Data.Migrations.";

    /// <summary>Every embedded migration, ordered by version.</summary>
    public static IReadOnlyList<Migration> All { get; } = Load();

    private static List<Migration> Load()
    {
        var assembly = typeof(MigrationCatalog).Assembly;
        var migrations = new List<Migration>();
        foreach (string resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(Prefix, StringComparison.Ordinal) && r.EndsWith(".sql", StringComparison.Ordinal)))
        {
            string file = resource[Prefix.Length..^4];
            int underscore = file.IndexOf('_');
            if (underscore <= 0 || !int.TryParse(file[..underscore], out int version)) throw new InvalidOperationException($"Bad migration name {file}");
            using Stream stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string sql = reader.ReadToEnd();
            migrations.Add(new Migration(version, file[(underscore + 1)..], sql, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sql)))));
        }
        migrations.Sort((a, b) => a.Version.CompareTo(b.Version));
        if (migrations.Select(m => m.Version).Distinct().Count() != migrations.Count) throw new InvalidOperationException("Duplicate migration version");
        return migrations;
    }
}
