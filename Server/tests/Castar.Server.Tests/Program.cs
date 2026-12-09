namespace Castar.Server.Tests;

internal static class Program
{
    private static Task<int> Main(string[] args)
    {
        var root = FindRepository();
        var artifacts = Path.GetFullPath(args.FirstOrDefault()
            ?? Path.Combine(Path.GetTempPath(), "CastarDatabaseTests-" + Guid.NewGuid().ToString("N")));
        if (Directory.Exists(artifacts) && Directory.EnumerateFileSystemEntries(artifacts).Any())
        {
            throw new InvalidOperationException("Use a new, empty artifact directory.");
        }

        Directory.CreateDirectory(artifacts);
        return new DatabaseChecks(root, artifacts).RunAsync();
    }

    private static string FindRepository()
    {
        for (var current = new DirectoryInfo(Directory.GetCurrentDirectory()); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "Castar.sln")))
            {
                return current.FullName;
            }
        }

        throw new InvalidOperationException("Run from the repository or its subdirectory.");
    }
}
