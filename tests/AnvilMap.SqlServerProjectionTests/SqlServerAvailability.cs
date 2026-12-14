using System.Diagnostics;

namespace AnvilMap.SqlServerProjectionTests;

public static class SqlServerAvailability
{
    public const string ConnectionStringVariable = "ANVILMAP_SQLSERVER_CONNECTION";

    private static readonly Lazy<string?> UnavailableReason = new(FindUnavailableReason);

    public static string? ExistingServerConnectionString =>
        Environment.GetEnvironmentVariable(ConnectionStringVariable) is { Length: > 0 } value ? value : null;

    public static string? SkipReason => UnavailableReason.Value;

    private static string? FindUnavailableReason()
    {
        if (ExistingServerConnectionString is not null)
        {
            return null;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo("docker", "info --format {{.ServerVersion}}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });

            if (process is null)
            {
                return "Docker couldn't be started.";
            }

            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
                return "Docker didn't respond within 15 seconds.";
            }

            return process.ExitCode == 0
                ? null
                : $"The Docker engine isn't running. Start Docker, or set {ConnectionStringVariable} to an existing SQL Server.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return $"Docker isn't installed. Install it, or set {ConnectionStringVariable} to an existing SQL Server.";
        }
    }
}

public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (SqlServerAvailability.SkipReason is { } reason)
        {
            Skip = reason;
        }
    }
}
