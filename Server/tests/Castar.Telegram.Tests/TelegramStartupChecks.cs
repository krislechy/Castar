using Castar.Server;
using Castar.Services.TelegramBot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Castar.Telegram.Tests;

internal static class TelegramStartupChecks
{
    internal static async Task RunAsync()
    {
        var directory = Directory.CreateTempSubdirectory("Castar-TelegramStartup-");
        var gate = Path.Combine(directory.FullName, "activation.lock");
        await File.WriteAllTextAsync(gate, "");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var host = CreateHost(gate, started))
            {
                await host.StartAsync();
                if (started.Task.IsCompleted)
                {
                    throw new InvalidOperationException("Telegram started before activation.");
                }

                File.Delete(gate);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await host.StopAsync();
            }

            await File.WriteAllTextAsync(gate, "");
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var host = CreateHost(gate, stopped))
            {
                await host.StartAsync();
                await host.StopAsync();
            }

            if (stopped.Task.IsCompleted)
            {
                throw new InvalidOperationException("Telegram was created during shutdown of an inactive server.");
            }
        }
        finally
        {
            File.Delete(gate);
            directory.Delete();
        }

        Console.WriteLine("PASS Telegram waits for activation and can shut down before polling starts");
    }

    private static IHost CreateHost(string gate, TaskCompletionSource started)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Castar:UpdateActivationGate"] = gate;
        builder.Services.AddSingleton<ServerActivationState>();
        builder.Services.AddSingleton<ClientProbe>();
        builder.Services.AddSingleton<Func<ICastarTelegramBotClient>>(provider => () =>
        {
            var client = provider.GetRequiredService<ClientProbe>();
            started.TrySetResult();
            return client;
        });
        builder.Services.AddHostedService<TelegramStartupService>();
        return builder.Build();
    }

    private sealed class ClientProbe : ICastarTelegramBotClient
    {
        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
