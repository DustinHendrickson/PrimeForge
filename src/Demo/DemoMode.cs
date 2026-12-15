using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace PrimeForge;

/// <summary>
/// The packaged app (PrimeForge.exe): a graph kept in a file beside it, reachable from this computer only, opened in the browser.
/// On when PrimeForge:Demo is true, or when the build set the PrimeForge.Demo switch (dotnet publish -p:PrimeForgeDemo=true).
/// </summary>
public static class DemoMode
{
    public const int PreferredPort = 5288;

    public static bool IsOn(IConfiguration configuration) =>
        configuration.GetValue<bool?>("PrimeForge:Demo") ?? (AppContext.TryGetSwitch("PrimeForge.Demo", out var packaged) && packaged);

    /// <summary>
    /// Applies the demo defaults; settings that were given (PrimeForge:GraphStore, urls) are left alone.
    /// </summary>
    public static void Configure(WebApplicationBuilder builder)
    {
        builder.Configuration["PrimeForge:GraphStore"] ??= "sqlite";
        // A console window people read: startup and problems, not every request
        builder.Configuration["Logging:LogLevel:Microsoft.AspNetCore"] ??= "Warning";
        // Answer only requests addressed to this computer (no other site can reach the API by DNS rebinding)
        builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1;[::1]";
        if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
            builder.WebHost.UseUrls($"http://localhost:{FreePort()}");
    }

    /// <summary>Prints where PrimeForge is and opens it in the default browser (unless PrimeForge:OpenBrowser is false).</summary>
    public static void Announce(WebApplication app)
    {
        var url = app.Urls.FirstOrDefault()?.Replace("://127.0.0.1", "://localhost").Replace("://[::1]", "://localhost") ?? $"http://localhost:{PreferredPort}";
        Console.WriteLine();
        Console.WriteLine($"  PrimeForge is running at {url}");
        Console.WriteLine(app.Services.GetRequiredService<ISemanticEdgeRepository>() is SqliteSemanticEdgeRepository saved
            ? $"  Memory is saved in {Path.GetFullPath(saved.Path)}; Start over in the app wipes it."
            : "  Memory lives in this process and is forgotten when PrimeForge stops.");
        Console.WriteLine("  Closing this window stops PrimeForge.");
        Console.WriteLine();
        if (!app.Configuration.GetValue("PrimeForge:OpenBrowser", true)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception e)
        {
            app.Logger.LogInformation(e, "Could not open a browser; open {Url} yourself", url);
        }
    }

    /// <summary>The preferred port when it is free (another PrimeForge may hold it), else any free port.</summary>
    private static int FreePort()
    {
        foreach (var port in new[] { PreferredPort, 0 })
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                var chosen = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                return chosen;
            }
            catch (SocketException)
            {
            }
        }
        return PreferredPort;
    }
}
