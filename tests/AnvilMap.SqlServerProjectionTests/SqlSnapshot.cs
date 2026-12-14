using System.Runtime.CompilerServices;

namespace AnvilMap.SqlServerProjectionTests;

public static class SqlSnapshot
{
    public const string UpdateVariable = "ANVILMAP_UPDATE_SNAPSHOTS";

    public static void Match(string sql, [CallerMemberName] string name = "", [CallerFilePath] string callerFile = "")
    {
        var directory = Path.Combine(Path.GetDirectoryName(callerFile)!, "Snapshots");
        var path = Path.Combine(directory, name + ".sql");
        var actual = Normalize(sql);

        if (!File.Exists(path) || Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, actual);

            if (Environment.GetEnvironmentVariable(UpdateVariable) != "1")
            {
                Assert.Fail($"No SQL snapshot existed for {name}, so one was written to {path}. Review it, commit it, and run the tests again.");
            }

            return;
        }

        Assert.Equal(Normalize(File.ReadAllText(path)), actual);
    }

    private static string Normalize(string sql) => sql.Replace("\r\n", "\n").Trim() + "\n";
}
