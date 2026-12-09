using System.Net;
using System.Text;
using Castar.Backend.Features.Receipts;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Castar.Server;
using Castar.Services.Receipts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

internal static class QueueConcurrency
{
    internal static async Task RunAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), "CastarParallelQueue-" + Guid.NewGuid() + ".sqlite");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:SqlitePath"] = path
        }).Build();
        var registrations = new ServiceCollection();
        registrations.AddSingleton<IBudgetEvents>(new NoEvents());
        registrations.AddCastarData(config);
        await using var services = registrations.BuildServiceProvider();
        var owner = new User { TelegramId = 42, Name = "Test" };
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CastarDbContext>();
            await CastarSqliteSchema.MigrateAsync(db);
            db.Users.Add(owner);
            await db.SaveChangesAsync();
            var queue = scope.ServiceProvider.GetRequiredService<ReceiptRetryQueue>();
            foreach (var source in new[] { "first", "second" })
            {
                await queue.EnqueueAsync(new ReceiptRetrySubmission("test", source, owner.Id, 42, 42, 1),
                    DateTime.UtcNow.AddHours(-1), null, 1, default);
            }
        }
        var settings = new SettingsModel
        {
            Systems = new Systems { IsEnableTelegramBot = true },
            TelegramBot = new Castar.Models.SettingsModel.TelegramBot { TelegramBotApi_KEY = "123456:test" },
            Receipts = new ReceiptSettings { Provider = "test", RetryMinutes = 1 }
        };
        var provider = new DelayedProvider();
        using var serverSettings = new ServerSettings(config, settings, [provider]);
        using var notifications = new ReceiptQueueNotifications(settings, NullLogger<ReceiptQueueNotifications>.Instance,
            new HttpClient(new TelegramResponse()));
        using var worker = new ReceiptImportQueue(services.GetRequiredService<IServiceScopeFactory>(), settings,
            serverSettings, [provider], notifications, TimeProvider.System,
            NullLogger<ReceiptImportQueue>.Instance, () => false);
        await worker.StartAsync(default);
        try
        {
            await provider.BothStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            provider.Release.TrySetResult();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (true)
            {
                await using var scope = services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<CastarDbContext>();
                if (await db.Purchases.CountAsync(deadline.Token) == 2 &&
                    await db.QueuedReceipts.CountAsync(deadline.Token) == 0)
                {
                    break;
                }
                await Task.Delay(10, deadline.Token);
            }
        }
        finally
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await worker.StopAsync(stop.Token);
        }
        Console.WriteLine("PASS retry worker starts two providers concurrently and commits each receipt/result exactly once");
    }

    private sealed class DelayedProvider : IReceiptProvider
    {
        private int started;
        public TaskCompletionSource BothStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Id => "test";
        public bool CanHandle(string query) => true;
        public string GetReceiptIdentity(ReceiptIdentitySource source) => throw new NotSupportedException();
        public async Task<Receipt> GetReceiptAsync(string query, CancellationToken token)
        {
            if (Interlocked.Increment(ref started) == 2)
            {
                BothStarted.TrySetResult();
            }
            await Release.Task.WaitAsync(token);
            return new Receipt(query, "Test", "Store", null, DateTimeOffset.UtcNow, "RSD", 10,
                [new ReceiptItem("Item", 1, 10, 10)]);
        }
    }

    private sealed class NoEvents : IBudgetEvents
    {
        public void Queue(BudgetChange purchases, BudgetChange incomes)
        {
        }
        public void QueueSynchronization(string kind, long? revision = null)
        {
        }
    }

    private sealed class TelegramResponse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"ok":true,"result":{"message_id":1,"date":0,"chat":{"id":42,"type":"private"},"text":"ok"}}
                    """, Encoding.UTF8, "application/json")
            });
    }
}
