namespace Castar.Server;

internal static class ServerHost
{
    internal static async Task<int> RunAsync(string[] args)
    {
        var version = typeof(ServerHost).Assembly.GetName().Version!.ToString(3);
        var builder = WebApplication.CreateBuilder(args);
        var configuration = builder.Configuration;
        await using var supervisedChild = await DesktopServerChild.OpenAsync(configuration);
        var activation = new ServerActivationState(configuration);
        var apiKey = configuration["Castar:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(apiKey) || apiKey.Length < 32 || apiKey.Any(char.IsWhiteSpace))
        {
            Console.Error.WriteLine("Set Castar__ApiKey to a random key of at least 32 characters without spaces.");
            return 2;
        }

        CastarHttpPipeline.Configure(builder);
        ServerServices.Configure(builder.Services, configuration, activation);

        await using var app = builder.Build();
        supervisedChild?.Watch(app.Lifetime);
        var keys = app.Services.GetRequiredService<ApiKeyStore>();
        CastarHttpPipeline.Map(app, version, activation, keys);

        if (!await ServerStartup.InitializeAsync(app, keys))
        {
            return 2;
        }

        await app.RunAsync();
        return 0;
    }
}
