using System.Text.Json;

namespace Castar.Server;

internal static class ServerStartup
{
    internal static async Task<bool> InitializeAsync(WebApplication app, ApiKeyStore keys)
    {
        try
        {
            await app.Services.GetRequiredService<ServerSettings>().InitializeAsync();
        }
        catch (Exception error) when (IsStateReadError(error))
        {
            Console.Error.WriteLine($"Cannot load Castar Server settings ({error.GetType().Name}).");
            return false;
        }

        await app.InitializeCastarDataAsync();

        try
        {
            await keys.InitializeAsync();
        }
        catch (Exception error) when (IsStateReadError(error))
        {
            Console.Error.WriteLine($"Cannot load Castar API keys ({error.GetType().Name}).");
            return false;
        }

        return true;
    }

    private static bool IsStateReadError(Exception error) =>
        error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException;
}
