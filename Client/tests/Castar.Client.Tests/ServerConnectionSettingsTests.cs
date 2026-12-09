using System.IO;
using Castar.Settings;

namespace Castar.Client.Tests;

internal static class ServerConnectionSettingsTests
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("Castar-ConnectionTest-");
        var firstServer = new Uri("https://first.example.test/");
        var secondServer = new Uri("https://second.example.test/");
        var firstKey = Guid.NewGuid().ToString("N");
        var secondKey = Guid.NewGuid().ToString("N");
        var settings = ClientSettings.Load(directory.FullName, directory.FullName);

        settings.SaveConnection(firstServer, firstKey);
        var first = settings.ServerConnection;
        settings.SaveConnection(secondServer, secondKey);

        Check(first.ServerUrl == firstServer.AbsoluteUri && first.ApiKey == firstKey,
            "captured settings keep their own server and key after reconnecting");
        var persisted = ClientSettings.Load(directory.FullName, directory.FullName).ServerConnection;
        Check(persisted == settings.ServerConnection && persisted.ApiKey == secondKey,
            "connection snapshot round-trips through the existing XML format");

        settings.Disconnect();
        Check(settings.ServerConnection.ServerUrl == secondServer.AbsoluteUri && settings.ServerConnection.ApiKey.Length == 0,
            "disconnect clears only the key");
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }

        Console.WriteLine("PASS " + name);
    }
}
