namespace AutoDev.Data.Migrations;

/// <summary>One embedded, ordered SQL migration (<c>NNNN_name.sql</c>).</summary>
public sealed record Migration(int Version, string Name, string Sql, string Sha256);
