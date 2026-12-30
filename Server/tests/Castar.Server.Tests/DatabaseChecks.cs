using Castar.Models.SettingsModel;
using Castar.Extensions;
using Castar.Api;
using Castar.Backend.Features.Shared;
using System.Globalization;
using Castar.Backend.Features.Users;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Castar.Backend.Features.Incomes;
using Castar.Backend.Features.Budget;
using Castar.Backend.Features.Receipts;
using Castar.Backend.Features.Purchases;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Castar.Server.Tests;

internal sealed class DatabaseChecks
{
    private readonly string root;
    private readonly string artifacts;

    internal DatabaseChecks(string root, string artifacts)
    {
        this.root = root;
        this.artifacts = artifacts;
    }

    internal async Task<int> RunAsync()
    {
        var checks = new (string Name, Func<Task> Run)[]
        {
            ("Shared text and money extensions", SharedExtensions),
            ("Architecture boundaries", Architecture),
            ("Fresh SQLite migrations and FK enforcement", Fresh),
            ("Legacy SQLite adoption, financial preservation and migration repeat", Existing),
            ("Technical purchase creation, compatibility and edits", TechnicalPurchase),
            ("Classification history and stale revisions", Classification),
            ("Concurrent purchase mutation", Concurrent),
            ("Receipt and queue result commit atomically across scopes", ReceiptAtomic),
            ("Category history rollback on revision overflow", Rollback),
            ("Budget event commit, cancellation and transaction rollback", Events),
            ("Mixed currencies, precision and fiscal receipt limits", Money),
            ("Manual purchase merge, stale selection and atomic rollback", MergePurchases)
        };
        var failureCount = 0;
        foreach (var check in checks)
        {
            try
            {
                await check.Run();
                Console.WriteLine("PASS " + check.Name);
            }
            catch (Exception error)
            {
                failureCount++;
                Console.Error.WriteLine("FAIL " + check.Name + Environment.NewLine + error);
            }
        }

        Console.WriteLine($"{checks.Length - failureCount}/{checks.Length} passed. SQLite artifacts: {artifacts}");
        return failureCount == 0 ? 0 : 1;
    }

    private Task SharedExtensions()
    {
        Equal<string?>(null, ((string?)null).TrimToNull(), "missing optional text");
        Equal<string?>(null, " \u00a0\t".TrimToNull(), "blank optional text");
        Equal("value", " value ".TrimToNull(), "trim optional text");
        Equal(0.01m, 0.005m.RoundToCents(), "positive midpoint");
        Equal(-0.01m, (-0.005m).RoundToCents(), "negative midpoint");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Equal("12.345 RSD", 12.345m.ToMoneyText("RSD"), "native precision retained");
            Equal("12.35 RSD", 12.345m.ToRoundedMoneyText("RSD"), "display rounding");
            Equal("0.00", 0m.ToMoneyText(null), "missing currency");
            Equal("3.469 RUB · 4.00 EUR", new[] { (1.2345m, (string?)"RUB"), (2.2345m, "RUB"), (4m, "EUR") }.ToMoneyText(),
                "currency groups and precision retained");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            Check(1234.567m.ToRoundedMoneyText("RUB").Contains(",57 RUB"), "current culture retained");
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        return Task.CompletedTask;
    }

    private CastarDbContext Open(string name) => new(new DbContextOptionsBuilder<CastarDbContext>()
        .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(artifacts, name + ".sqlite"), ForeignKeys = true, Pooling = false }.ToString()).Options);

    private async Task<CastarDbContext> FreshContext(string name)
    {
        var db = Open(name);
        await CastarSqliteSchema.MigrateAsync(db);
        return db;
    }

    private async Task Integrity(CastarDbContext db)
    {
        await db.Database.OpenConnectionAsync();
        using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        Equal("ok", (string)(await command.ExecuteScalarAsync())!, "SQLite integrity");
        command.CommandText = "PRAGMA foreign_key_check";
        using var reader = await command.ExecuteReaderAsync();
        Check(!await reader.ReadAsync(), "SQLite foreign keys");
    }

    private async Task Fresh()
    {
        await using var db = await FreshContext("fresh");
        Check((await db.Database.GetAppliedMigrationsAsync()).Count() == db.Database.GetMigrations().Count(), "all migrations applied");
        Check(await db.BudgetCategories.AnyAsync(), "default categories seeded");
        db.Incomes.Add(new Income { UserId = Guid.NewGuid(), Sum = 1, Source = "missing owner", AddedOn = DateTime.UtcNow });
        await ExpectAsync<DbUpdateException>(() => db.SaveChangesAsync(), "Expected FK rejection",
            error => error.InnerException is SqliteException { SqliteExtendedErrorCode: 787 });
        db.ChangeTracker.Clear();
        await Integrity(db);
    }

    private async Task Existing()
    {
        await using var db = Open("existing");
        await db.GetService<IMigrator>().MigrateAsync("20261115161751_InitialSqlite");
        var user = Guid.NewGuid().ToString().ToUpperInvariant();
        var purchase = Guid.NewGuid().ToString().ToUpperInvariant();
        var item = Guid.NewGuid().ToString().ToUpperInvariant();
        var income = Guid.NewGuid().ToString().ToUpperInvariant();
        await db.Database.ExecuteSqlAsync($"INSERT INTO Users (Id,TelegramId,Name,Sex,Color,CreatedOn) VALUES ({user},0,'Legacy',0,X'01020304','2026-10-01 00:00:00')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Incomes (Id,UserId,Sum,Source,AddedOn,CreatedOn) VALUES ({income},{user},'123.45','Legacy income','2026-10-25 02:30:00','2026-10-25 02:30:00')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Purchases (Id,UserId,Name,TotalSum,Currency,AddedOn,CreatedOn) VALUES ({purchase},{user},'Legacy receipt','77.77','RSD','2026-10-25 02:30:00','2026-10-25 02:30:00')");
        await db.Database.ExecuteSqlAsync($"INSERT INTO Items (Id,PurchaseId,Name,Quantity,Price,Sum,CreatedOn) VALUES ({item},{purchase},'Legacy line',2,'25.0','50.0','2026-10-25 02:30:00')");
        // Exercise adoption of a supported pre-migrations SQLite, not merely updating an empty DB.
        await db.Database.ExecuteSqlRawAsync("DROP TABLE __EFMigrationsHistory");
        await CastarSqliteSchema.MigrateAsync(db);
        var saved = await db.Purchases.Include(p => p.Items).Include(p => p.Adjustment).SingleAsync();
        Equal(77.77m, saved.GetAmountsByCurrency().Single().Amount, "receipt total survives item amount migration");
        Equal(27.77m, saved.Adjustment!.Amount, "receipt discrepancy represented exactly");
        Check(!saved.IsTechnical, "legacy purchases remain ordinary");
        Check(!saved.IsManual, "legacy receipt is excluded from manual merge");
        Equal(123.45m, (await db.Incomes.SingleAsync()).Sum, "income amount preserved");
        var date = saved.AddedOn;
        await CastarSqliteSchema.MigrateAsync(db);
        db.ChangeTracker.Clear();
        Equal(date, (await db.Purchases.SingleAsync()).AddedOn, "legacy UTC conversion is not repeated");
        Equal(1, await db.PurchaseAdjustments.CountAsync(), "repeated migration does not duplicate adjustment");
        await db.GetService<IMigrator>().MigrateAsync("20261122185645_ItemCurrencies");
        await db.Database.OpenConnectionAsync();
        using (var command = db.Database.GetDbConnection().CreateCommand())
        {
            command.CommandText = "SELECT TotalSum FROM Purchases";
            Equal(77.77m, Convert.ToDecimal(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture), "down migration preserves financial total");
        }
        await db.GetService<IMigrator>().MigrateAsync("20261122192025_RemoveLegacyPurchaseCategory");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO Purchases (Id, UserId, Name, AddedOn, CreatedOn) VALUES
                ({Guid.NewGuid()}, {user}, 'Before subscriptions', '2026-11-21 12:00:00', '2026-11-21 12:00:00'),
                ({Guid.NewGuid()}, {user}, 'Unknown origin', '2026-11-23 12:00:00', '2026-11-23 12:00:00');
            """);
        await CastarSqliteSchema.MigrateAsync(db);
        db.ChangeTracker.Clear();
        Equal(27.77m, (await db.PurchaseAdjustments.SingleAsync()).Amount, "down/up restores adjustment");
        Check((await db.Purchases.SingleAsync(row => row.Name == "Before subscriptions")).IsManual, "known manual legacy purchase can be merged");
        Check(!(await db.Purchases.SingleAsync(row => row.Name == "Unknown origin")).IsManual, "unknown legacy origin is not assumed manual");
        await Integrity(db);
    }

    private async Task<(Guid Purchase, Guid Item, Guid Category, Guid Owner)> Seed(CastarDbContext db, string name = "Coffee")
    {
        var user = new User { Name = "Fixture" };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var category = await db.BudgetCategories.Where(x => x.Kind == "purchase").Select(x => x.Id).FirstAsync();
        var p = new Purchase { UserId = user.Id, Name = "Fixture purchase", Currency = "RSD", RetailPlace = "Fixture shop", AddedOn = new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Utc) };
        p.Items.Add(new Item { Name = name, Quantity = 2.5, Price = 12.34m, Currency = "RSD", CategoryState = ItemCategoryState.Pending });
        await new CreatePurchaseHandler(db).AddAsync(p);
        return (p.Id, p.Items.Single().Id, category, user.Id);
    }

    private async Task TechnicalPurchase()
    {
        await using var db = await FreshContext("technical");
        var owner = (await Seed(db)).Owner;
        var settings = new SettingsModel();
        var create = new CreateManualPurchaseHandler(new PurchaseQueries(db), new CreatePurchaseHandler(db),
            new UserQueries(db), settings, db, new RecordedEvents());
        var edit = new EditPurchaseHeaderHandler(db, settings);
        var id = Guid.NewGuid();
        var header = new PurchaseWriteDto("Technical", null, null, new DateTime(2026, 12, 1, 12, 0, 0))
        {
            UserId = owner,
            IsTechnical = true
        };
        await create.HandleAsync(new(id, header, [new("Item", 2, 12.34m)]), true, default);
        async Task Verify(bool expected, long revision)
        {
            db.ChangeTracker.Clear();
            var purchase = await db.Purchases.Include(x => x.Items).SingleAsync(x => x.Id == id);
            var dto = PurchaseModel.PurchaseDtoFrom(purchase, null, purchase.Items, deferItems: false);
            Check(dto.IsTechnical == expected && dto.Revision == revision && dto.UserId == owner, "technical flag and revision");
            Equal(24.68m, dto.TotalSum, "technical flag preserves amount");
        }

        await Verify(true, 0);
        var legacy = header with { Name = "Renamed", IsTechnical = null };
        await edit.HandleAsync(id, 0, legacy, true, default);
        await Verify(true, 1);
        await edit.HandleAsync(id, 1, legacy with { IsTechnical = false }, true, default);
        await Verify(false, 2);
        await edit.HandleAsync(id, 2, legacy with { IsTechnical = true }, true, default);
        await Verify(true, 3);
    }

    private async Task Classification()
    {
        await using var db = await FreshContext("classification");
        var first = await Seed(db);
        var edited = await new EditPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents()).EditPurchaseItemAsync(first.Purchase, first.Item, 0, "Coffee", 2.5, 12.34m,
            categoryId: first.Category, updateCategory: true);
        Equal(PurchaseMutationResult.Applied, edited, "manual confirmation");
        Equal(1, await db.ItemCategoryHistory.CountAsync(), "manual confirmation writes history");
        var second = await Seed(db);
        db.ChangeTracker.Clear();
        var classification = new PurchaseClassification(db);
        var pending = (await classification.GetPendingClassificationAsync(100, default)).Single(x => x.PurchaseId == second.Purchase);
        Check(pending.Items.Single().HasHistory, "same normalized product/merchant has history");
        Equal(first.Category, pending.Items.Single().CategoryId!.Value, "history category exposed");
        // Remembered manual choice wins over a classifier's null result.
        Equal(PurchaseMutationResult.Applied, await classification.ApplyClassificationAsync(second.Purchase, 0,
            new Dictionary<Guid, Guid?> { [second.Item] = null }, default), "history applied");
        db.ChangeTracker.Clear();
        Equal(first.Category, (await db.Items.SingleAsync(x => x.Id == second.Item)).BudgetCategoryId!.Value, "manual choice retained");
        Equal(PurchaseMutationResult.Conflict, await classification.ApplyClassificationAsync(second.Purchase, 0,
            new Dictionary<Guid, Guid?> { [second.Item] = null }, default), "stale purchase revision rejected");
        var incomeCategory = await db.BudgetCategories.Where(x => x.Kind == "income").Select(x => x.Id).FirstAsync();
        var confirmed = new Income
        {
            UserId = first.Owner,
            Sum = 123.456m,
            Currency = "RSD",
            Source = "Salary",
            AddedOn = DateTime.UtcNow,
            CategoryId = incomeCategory,
            CategoryState = IncomeCategoryState.Confirmed
        };
        await new CreateIncomeHandler(db, new UserQueries(db), new SettingsModel()).AddAsync(confirmed);
        var next = new Income { UserId = first.Owner, Sum = 25, Currency = "RSD", Source = "Salary", AddedOn = DateTime.UtcNow };
        await new CreateIncomeHandler(db, new UserQueries(db), new SettingsModel()).AddAsync(next);
        db.ChangeTracker.Clear();
        var incomes = new IncomeClassification(db);
        Equal(IncomeClassificationResult.Applied, await incomes.ApplyClassificationAsync(next.Id, 0, null, default), "income history applied");
        Equal(IncomeClassificationResult.Conflict, await incomes.ApplyClassificationAsync(next.Id, 0, null, default), "income stale revision rejected");
        db.ChangeTracker.Clear();
        Equal(incomeCategory, (await db.Incomes.SingleAsync(x => x.Id == next.Id)).CategoryId!.Value, "income category retained");
        Equal(1, await db.IncomeCategoryHistory.CountAsync(), "income history persisted");
        await Integrity(db);
    }

    private async Task Concurrent()
    {
        (Guid Purchase, Guid Item, Guid Category, Guid Owner) row;
        await using (var db = await FreshContext("concurrent"))
        {
            row = await Seed(db);
        }

        using var barrier = new Barrier(2);
        async Task<bool> Edit(string name)
        {
            await using var db = Open("concurrent");
            // Preload the same revision in two contexts so optimistic concurrency is exercised even if SQL serializes writes.
            await db.Purchases.Include(x => x.Items).SingleAsync();
            barrier.SignalAndWait(TimeSpan.FromSeconds(10));
            try
            {
                return await new EditPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents()).EditPurchaseItemAsync(row.Purchase, row.Item, 0, name, 2.5, 20m) == PurchaseMutationResult.Applied;
            }
            catch (DbUpdateConcurrencyException) { return false; }
        }
        var outcomes = await Task.WhenAll(Task.Run(() => Edit("Winner A")), Task.Run(() => Edit("Winner B")));
        Equal(1, outcomes.Count(x => x), "one concurrent writer commits");
        await using var verify = Open("concurrent");
        Equal(1L, (await verify.Purchases.SingleAsync()).Revision, "revision increments once");
        Equal(50m, (await verify.Items.SingleAsync()).Sum, "one financial edit persisted");
        await Integrity(verify);
    }

    private async Task ReceiptAtomic()
    {
        Guid owner;
        await using (var db = await FreshContext("receipt-atomic"))
        {
            var user = new User { TelegramId = 42, Name = "Receipt owner" };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            owner = user.Id;
            var queue = new ReceiptRetryQueue(db, new ImportReceiptPurchase(db));
            Check(await queue.EnqueueAsync(new("fixture", "fixture-source", owner, 42, 42, 1), DateTime.UtcNow.AddMinutes(-5), null, 1, default), "receipt enqueued");
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER qa_fail_result BEFORE UPDATE OF Result ON QueuedReceipts WHEN NEW.Result IS NOT NULL BEGIN SELECT RAISE(ABORT,'qa fail result'); END");
        }
        Purchase Receipt() => new()
        {
            Name = "Atomic receipt",
            TotalSum = 42.77m,
            Currency = "RSD",
            ReceiptDate = new DateOnly(2026, 10, 25),
            AddedOn = DateTime.UtcNow
        };
        await using (var db = Open("receipt-atomic"))
        {
            var queue = new ReceiptRetryQueue(db, new ImportReceiptPurchase(db));
            var row = (await queue.GetNextAsync(true, default))!;
            await ExpectAsync<DbUpdateException>(
                () => queue.CompleteImportAsync(row, Receipt(), "fixture", "receipt-id", "Saved", default),
                "Expected queue result trigger failure",
                error => error.InnerException is SqliteException { SqliteExtendedErrorCode: 1811 });
        }
        await using (var db = Open("receipt-atomic"))
        {
            Equal(0, await db.Purchases.CountAsync(), "failed result commit rolls back receipt insert");
            Check((await db.QueuedReceipts.SingleAsync()).Result is null, "failed result remains pending");
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER qa_fail_result");
            var queue = new ReceiptRetryQueue(db, new ImportReceiptPurchase(db));
            var row = (await queue.GetNextAsync(true, default))!;
            await queue.CompleteImportAsync(row, Receipt(), "fixture", "receipt-id", "Saved", default);
        }
        await using (var db = Open("receipt-atomic"))
        {
            var purchase = await db.Purchases.Include(x => x.Items).Include(x => x.Adjustment).SingleAsync();
            Equal(42.77m, purchase.GetAmountsByCurrency().Single().Amount, "retry commits one exact receipt amount");
            var queue = new ReceiptRetryQueue(db, new ImportReceiptPurchase(db));
            var row = (await queue.GetNextAsync(false, default))!;
            Equal("Saved", row.Result, "completed result survives scope disposal and disabled import");
            await queue.CompleteDeliveryAsync(row, DateTime.UtcNow, null, default);
        }
        await using var verify = Open("receipt-atomic");
        Equal(1, await verify.Purchases.CountAsync(), "exactly one purchase after retry");
        Equal(0, await verify.QueuedReceipts.CountAsync(), "delivery completion persists in new scope");
        await Integrity(verify);
    }
    private async Task Rollback()
    {
        (Guid Purchase, Guid Item, Guid Category, Guid Owner) row;
        await using (var db = await FreshContext("rollback"))
        {
            row = await Seed(db, "Rollback unique");
            await db.Purchases.ExecuteUpdateAsync(s => s.SetProperty(x => x.Revision, long.MaxValue));
        }
        await using (var db = Open("rollback"))
        {
            var handler = new EditPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents());
            await ExpectAsync<OverflowException>(() => handler.EditPurchaseItemAsync(
                row.Purchase, row.Item, long.MaxValue, "Rollback unique", 2.5, 12.34m,
                categoryId: row.Category, updateCategory: true), "Expected revision overflow");
        }
        await using var verify = Open("rollback");
        Equal(0, await verify.ItemCategoryHistory.CountAsync(), "SQL history insert rolled back after later overflow");
        var item = await verify.Items.SingleAsync();
        Check(item.BudgetCategoryId is null && item.CategoryState == ItemCategoryState.Pending, "item category unchanged");
        Equal(long.MaxValue, (await verify.Purchases.SingleAsync()).Revision, "revision unchanged");
        await Integrity(verify);
    }

    private async Task Events()
    {
        Guid owner;
        await using (var seed = await FreshContext("events"))
        {
            var user = new User { Name = "Events" };
            seed.Users.Add(user);
            await seed.SaveChangesAsync();
            owner = user.Id;
        }
        var recorder = new RecordedEvents();
        await using var db = new CastarDbContext(new DbContextOptionsBuilder<CastarDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(artifacts, "events.sqlite"), ForeignKeys = true, Pooling = false }.ToString())
            .AddInterceptors(new BudgetSaveInterceptor(recorder)).Options);
        var income = new Income { UserId = owner, Source = "Committed", Sum = 10.01m, Currency = "RSD", AddedOn = DateTime.UtcNow };
        recorder.OnChange = () =>
        {
            using var observer = Open("events");
            Equal(1, observer.Incomes.Count(), "event observer sees committed row");
        };
        db.Incomes.Add(income);
        await db.SaveChangesAsync();
        Equal(1, recorder.Changes.Count, "one committed notification");
        Equal(income.Id, recorder.Changes[0].Incomes.EntityId!.Value, "event identifies committed income");
        recorder.OnChange = null;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            db.Incomes.Add(new Income { UserId = owner, Source = "Rolled back", Sum = 99m, AddedOn = DateTime.UtcNow });
            await db.SaveChangesAsync();
            Equal(1, recorder.Changes.Count, "outer transaction is not announced before commit");
            await transaction.RollbackAsync();
        }
        db.ChangeTracker.Clear();
        db.Incomes.Add(new Income { UserId = owner, Source = "Cancelled", Sum = 99m, AddedOn = DateTime.UtcNow });
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await ExpectAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancellation.Token), "Expected cancellation");
        Equal(1, recorder.Changes.Count, "cancelled write sends no notification");
        db.ChangeTracker.Clear();
        Equal(1, await db.Incomes.CountAsync(), "rollback/cancellation leave no rows");
        await Integrity(db);
    }
    private async Task Money()
    {
        await using var db = await FreshContext("money");
        var row = await Seed(db);
        Equal(PurchaseMutationResult.Applied, await new AddPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents()).AddPurchaseItemAsync(row.Purchase, 0, "EUR line", 3, 0.333m, currency: "EUR"), "mixed currency add");
        db.ChangeTracker.Clear();
        var p = await db.Purchases.Include(x => x.Items).SingleAsync();
        Equal(0.999m, p.GetAmountsByCurrency().Single(x => x.Currency == "EUR").Amount, "native precision retained");
        Equal(30.850m, p.GetAmountsByCurrency().Single(x => x.Currency == "RSD").Amount, "native fractional quantity retained");
        Equal(0m, p.TotalSum, "mixed currencies are not silently added");
        var legacy = new Purchase();
        Equal((1.01m, 2.53m), legacy.CalculateManualItemAmounts(2.5, 1.005m), "legacy price and line midpoint rounding");
        p.ReceiptDate = new DateOnly(2026, 10, 25);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Equal(PurchaseMutationResult.FiscalItemAddition, await new AddPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents()).AddPurchaseItemAsync(p.Id, p.Revision, "Forbidden", 1, 1), "fiscal add rejected");
        Equal(PurchaseMutationResult.FiscalItemDeletion, await new DeletePurchaseItemHandler(db).DeletePurchaseItemAsync(p.Id, row.Item, p.Revision), "fiscal delete rejected");
        Equal(PurchaseMutationResult.FiscalItemAmounts, await new EditPurchaseItemHandler(db, new SettingsModel(), new RecordedEvents()).EditPurchaseItemAsync(p.Id, row.Item, p.Revision, "Coffee", 5, 12.34m), "fiscal quantities rejected");
        await Integrity(db);
    }

    private async Task MergePurchases()
    {
        await using var db = await FreshContext("merge-purchases");
        var seed = await Seed(db);
        var target = await db.Purchases.SingleAsync();
        target.IsManual = true;
        var date = target.AddedOn!.Value;
        var source = new Purchase { Name = "Source", UserId = seed.Owner, AddedOn = date.AddHours(1), IsManual = true };
        var line = new Item { Name = "EUR line", Quantity = 3, Price = 0.333m, Currency = "EUR", BudgetCategoryId = seed.Category, CategoryState = ItemCategoryState.Confirmed };
        source.Items.Add(line);
        var subscription = new Purchase { Name = "Subscription", UserId = seed.Owner, AddedOn = date };
        var receipt = new Purchase { Name = "Receipt", UserId = seed.Owner, AddedOn = date, IsManual = true, ReceiptDate = DateOnly.FromDateTime(date) };
        var otherDay = new Purchase { Name = "Other date", UserId = seed.Owner, AddedOn = date.AddDays(1), IsManual = true };
        var create = new CreatePurchaseHandler(db);
        foreach (var purchase in new[] { source, subscription, receipt, otherDay })
        {
            await create.AddAsync(purchase);
        }

        db.ChangeTracker.Clear();
        var handler = new MergePurchasesHandler(db);
        var targetRevision = new PurchaseRevisionDto(target.Id, target.Revision);
        var sourceRevision = new PurchaseRevisionDto(source.Id, source.Revision);
        var selection = new[] { targetRevision, sourceRevision };
        foreach (var excluded in new[] { subscription, receipt, otherDay })
        {
            var invalid = await handler.HandleAsync(target.Id, [targetRevision, new(excluded.Id, excluded.Revision)], default);
            Equal(FeatureOutcome.Invalid, invalid.Outcome, "ineligible purchase rejected");
        }

        var stale = await handler.HandleAsync(target.Id, [targetRevision, sourceRevision with { Revision = sourceRevision.Revision + 1 }], default);
        Equal(FeatureOutcome.Conflict, stale.Outcome, "stale selection rejected");

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER RejectPurchaseDelete BEFORE DELETE ON Purchases
            BEGIN SELECT RAISE(ABORT, 'reject purchase deletion'); END;
            """);
        await ExpectAsync<DbUpdateException>(() => handler.HandleAsync(target.Id, selection, default), "merge should fail when source deletion fails");
        db.ChangeTracker.Clear();
        Equal(source.Id, (await db.Items.SingleAsync(item => item.Id == line.Id)).PurchaseId, "failed save rolls back move");
        Equal(target.Revision, (await db.Purchases.SingleAsync(purchase => purchase.Id == target.Id)).Revision, "failed save rolls back revision");

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectPurchaseDelete");
        db.ChangeTracker.Clear();
        Equal(FeatureOutcome.NoContent, (await handler.HandleAsync(target.Id, selection, default)).Outcome, "manual purchase merge");
        db.ChangeTracker.Clear();
        var saved = await db.Purchases.Include(purchase => purchase.Items).SingleAsync(purchase => purchase.Id == target.Id);
        Check(!await db.Purchases.AnyAsync(purchase => purchase.Id == source.Id), "source purchase removed");
        Equal(2, saved.Items.Count, "both positions retained");
        Equal(target.Name, saved.Name, "destination title retained");
        Equal(target.RateDate, saved.RateDate, "destination historical rate date retained");
        Equal(target.Revision + 1, saved.Revision, "destination revision updated");
        var moved = saved.Items.Single(item => item.Id == line.Id);
        Equal(0.999m, moved.Sum, "native sum retains precision");
        Equal("EUR", moved.Currency, "currency retained");
        Equal<Guid?>(seed.Category, moved.BudgetCategoryId, "category retained");
        Equal(ItemCategoryState.Confirmed, moved.CategoryState, "category confirmation retained");
        Equal<int?>(1, db.Entry(moved).Property<int?>("LineNumber").CurrentValue, "source positions appended");
        Equal(FeatureOutcome.Conflict, (await handler.HandleAsync(target.Id, selection, default)).Outcome, "repeat cannot move positions twice");
        await Integrity(db);
    }

    private Task Architecture()
    {
        foreach (var assembly in new[] { typeof(CastarDbContext).Assembly, typeof(Purchase).Assembly })
        {
            var references = assembly.GetReferencedAssemblies().Select(x => x.Name ?? "").ToArray();
            Check(!references.Any(x => Regex.IsMatch(x, "^(Microsoft\\.AspNetCore|Castar\\.(Server|DAL|BL))")), assembly.GetName().Name + " has no HTTP/legacy dependency");
            if (assembly == typeof(Purchase).Assembly)
            {
                Check(!references.Any(x => x.StartsWith("Microsoft.EntityFrameworkCore")), "Domain has no EF reference");
            }
        }
        foreach (var project in new[] { "Castar.Backend", "Castar.Models" })
        {
            var projectDirectory = project == "Castar.Backend" ? Path.Combine(root, "Server", project) : Path.Combine(root, project);
            var doc = XDocument.Load(Path.Combine(projectDirectory, project + ".csproj"));
            var dependencies = doc.Descendants().Where(x => x.Name.LocalName.EndsWith("Reference")).Select(x => x.Attribute("Include")?.Value ?? "");
            Check(!dependencies.Any(x => Regex.IsMatch(x, "AspNetCore|Castar\\.(Server|DAL|BL)")), project + " project boundary");
        }
        var endpointFiles = Directory.GetFiles(Path.Combine(root, "Server", "Castar.Server"), "*.cs", SearchOption.AllDirectories)
            .Where(x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(x => Path.GetFileName(x).Contains("Endpoint", StringComparison.OrdinalIgnoreCase)).ToArray();
        Check(endpointFiles.Length > 0, "endpoint files found");
        foreach (var file in endpointFiles)
        {
            var source = File.ReadAllText(file);
            Check(!Regex.IsMatch(source, @"\b(DbContext|CastarDbContext|EntityFrameworkCore|IQueryable|DbSet|AsNoTracking|Include|ThenInclude|ToListAsync|ToArrayAsync|SingleAsync|ExecuteUpdateAsync|ExecuteDeleteAsync|ExecuteSqlRawAsync|ExecuteSqlAsync|FromSql|FromSqlRaw|BeginTransactionAsync|CreateCommand)\b"),
                "transport endpoint contains no persistence/query implementation: " + Path.GetRelativePath(root, file));
        }
        return Task.CompletedTask;
    }

    private static async Task ExpectAsync<TException>(Func<Task> operation, string message,
        Func<TException, bool>? matches = null) where TException : Exception
    {
        try
        {
            await operation();
        }
        catch (TException error) when (matches is null || matches(error))
        {
            return;
        }

        throw new InvalidOperationException(message);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException(name);
        }
    }

    private static void Equal<T>(T expected, T actual, string name) => Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{name}: expected {expected}, actual {actual}");
}
