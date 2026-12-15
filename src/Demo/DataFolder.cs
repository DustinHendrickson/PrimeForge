namespace PrimeForge;

/// <summary>
/// Where PrimeForge keeps what it saves (the graph file, molecules): PrimeForge:DataDirectory, else a "data" folder
/// beside the app. An empty PrimeForge:DataDirectory turns saving off.
/// </summary>
public static class DataFolder
{
    public static string? Resolve(IConfiguration configuration)
    {
        var directory = configuration["PrimeForge:DataDirectory"];
        return directory == "" ? null : directory ?? Path.Combine(AppContext.BaseDirectory, "data");
    }

    /// <summary>The SQLite graph file: PrimeForge:GraphFile, else graph.db in the data folder; null when saving is off.</summary>
    public static string? GraphFile(IConfiguration configuration) =>
        configuration["PrimeForge:GraphFile"] is { Length: > 0 } file ? file
        : Resolve(configuration) is { } folder ? Path.Combine(folder, "graph.db")
        : null;
}
