using System.Net;
using System.Text;
using Castar.Backend.Features.Receipts;
using Castar.Backend.Features.Shared;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Castar.Server;
using Castar.Services.Receipts;
using Castar.Services.TelegramBot;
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
        await VerifyCameraAsync(services, settings, serverSettings, notifications, provider);
        await VerifyCameraBroadcastAsync(services, settings, serverSettings, owner);
    }

    private static async Task VerifyCameraBroadcastAsync(ServiceProvider services, SettingsModel settings,
        ServerSettings serverSettings, User owner)
    {
        settings.Systems.IsEnableTelegramBot = true;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CastarDbContext>();
        db.Users.AddRange(new User { Name = "Recipient", TelegramId = 43 },
            new User { Name = "Muted", TelegramId = 44, TelegramNotificationsEnabled = false });
        await db.SaveChangesAsync();

        var provider = new DelayedProvider();
        var telegram = new TelegramResponse();
        using var notifications = new ReceiptQueueNotifications(settings, NullLogger<ReceiptQueueNotifications>.Instance,
            new HttpClient(telegram));
        using var worker = new ReceiptImportQueue(services.GetRequiredService<IServiceScopeFactory>(), settings,
            serverSettings, [provider], notifications, TimeProvider.System,
            NullLogger<ReceiptImportQueue>.Instance, () => false);
        var scanner = new LocalReceiptScanner(scope.ServiceProvider.GetRequiredService<Castar.Backend.Features.Users.UserQueries>(),
            settings, worker);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        await worker.StartAsync(token);
        try
        {
            await scanner.HandleAsync("scan", $"{owner.Id:D} camera-first", token);
            await scanner.HandleAsync("scan", $"{owner.Id:D} camera-second", token);
            await provider.BothStarted.Task.WaitAsync(token);
            var duplicate = await worker.SubmitAsync(new ReceiptRetryRequest(" camera-first ", owner.Id, 42, 42, 8), token);
            if (duplicate.Queued || duplicate.Error is null)
            {
                throw new InvalidOperationException("Telegram must share the active camera queue entry.");
            }
            if (!telegram.Recipients.IsEmpty)
            {
                throw new InvalidOperationException("Notification sent before the purchases were saved.");
            }
            provider.Release.TrySetResult();
            await WaitForDeliveryAsync();
            await scanner.HandleAsync("scan", $"{owner.Id:D} camera-first", token);
            await WaitForDeliveryAsync();
            if (!telegram.Recipients.Order().SequenceEqual(new long[] { 42, 42, 43, 43 }))
            {
                throw new InvalidOperationException("Each camera receipt must reach the owner and each enabled recipient once.");
            }

            var telegramRequest = new ReceiptRetryRequest("telegram-retry", owner.Id, 42, 42, 9);
            var submission = await worker.SubmitAsync(telegramRequest, token);
            while (!await db.QueuedReceipts.AnyAsync(row => row.AcknowledgementMessageId != null, token))
            {
                await Task.Delay(20, token);
            }
            var pending = await db.QueuedReceipts.AsNoTracking().SingleAsync(token);
            if (!submission.Queued || pending.NextAttemptUtc <= pending.LastAttemptUtc)
            {
                throw new InvalidOperationException("Temporary provider failure must persist a future retry.");
            }
            await scanner.HandleAsync("scan", $"{owner.Id:D} telegram-retry", token);
            if (await db.QueuedReceipts.CountAsync(token) != 1)
            {
                throw new InvalidOperationException("Camera must share the Telegram retry.");
            }
            await db.QueuedReceipts.ExecuteUpdateAsync(update => update.SetProperty(row => row.NextAttemptUtc, DateTime.UtcNow), token);
            await worker.SubmitAsync(new ReceiptRetryRequest("wake-worker", owner.Id, 0, 0, 0), token);
            await WaitForDeliveryAsync();
            if (await db.Purchases.CountAsync(row => row.ReceiptSource == "telegram-retry", token) != 1 ||
                await db.Purchases.CountAsync(row => row.ReceiptSource == "wake-worker", token) != 1)
            {
                throw new InvalidOperationException("A scheduled retry and a new scan must each save one purchase.");
            }
        }
        finally
        {
            await worker.StopAsync(default);
        }
        Console.WriteLine("PASS parallel camera scans notify all enabled users once, including the owner");
        Console.WriteLine("PASS Telegram and camera share duplicates, retry scheduling and import");

        async Task WaitForDeliveryAsync()
        {
            while (await db.QueuedReceipts.AnyAsync(token))
            {
                await Task.Delay(20, token);
            }
        }
    }

    private static async Task VerifyCameraAsync(ServiceProvider services, SettingsModel settings,
        ServerSettings serverSettings, ReceiptQueueNotifications notifications, DelayedProvider provider)
    {
        settings.Systems.IsEnableTelegramBot = false;
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CastarDbContext>();
        var selected = new User { Name = "Camera owner" };
        db.Users.AddRange(new User { Name = "Another owner" }, selected);
        await db.SaveChangesAsync();
        using var worker = new ReceiptImportQueue(services.GetRequiredService<IServiceScopeFactory>(), settings,
            serverSettings, [provider], notifications, TimeProvider.System,
            NullLogger<ReceiptImportQueue>.Instance, () => false);
        var scanner = new LocalReceiptScanner(scope.ServiceProvider.GetRequiredService<Castar.Backend.Features.Users.UserQueries>(),
            settings, worker);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var command = $"{selected.Id:D} camera-code";
        await scanner.HandleAsync("scan", command, token);
        await scanner.HandleAsync("scan", command, token);
        if (await db.QueuedReceipts.CountAsync(token) != 1)
        {
            throw new InvalidOperationException("Repeated camera frames must share one queue entry.");
        }

        await worker.StartAsync(token);
        try
        {
            while (await db.QueuedReceipts.AnyAsync(token))
            {
                await Task.Delay(20, token);
            }
            var purchase = await db.Purchases.Include(row => row.Items).SingleAsync(row => row.UserId == selected.Id, token);
            if (purchase.MessageId != 0 || purchase.TotalSum != 10)
            {
                throw new InvalidOperationException("Unexpected camera receipt.");
            }
        }
        finally
        {
            await worker.StopAsync(default);
        }
        Console.WriteLine("PASS camera imports once for the selected owner without Telegram");
    }

    private sealed class DelayedProvider : IReceiptProvider
    {
        private int started;
        private int retryAttempts;
        public TaskCompletionSource BothStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Id => "test";
        public bool CanHandle(string query) => true;
        public string GetReceiptIdentity(ReceiptIdentitySource source) => throw new NotSupportedException();
        public async Task<Receipt> GetReceiptAsync(string query, CancellationToken token)
        {
            if (query == "telegram-retry" && Interlocked.Increment(ref retryAttempts) == 1)
            {
                throw new TimeoutException();
            }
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
        public System.Collections.Concurrent.ConcurrentQueue<long> Recipients { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            using var json = System.Text.Json.JsonDocument.Parse(body);
            Recipients.Enqueue(long.Parse(json.RootElement.GetProperty("chat_id").ToString()));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"ok":true,"result":{"message_id":1,"date":0,"chat":{"id":42,"type":"private"},"text":"ok"}}
                    """, Encoding.UTF8, "application/json")
            };
        }
    }
}
