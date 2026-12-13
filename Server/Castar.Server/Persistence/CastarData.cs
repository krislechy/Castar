using Castar.Backend.Features.Budget;
using Castar.Backend.Persistence;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Castar.Server;

public static class CastarData
{
    public static IServiceCollection AddCastarData(this IServiceCollection services, IConfiguration configuration)
    {
        var engine = configuration["Database:Engine"]?.Trim();
        if (!string.IsNullOrEmpty(engine) && !engine.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Castar поддерживает только SQLite. Укажите путь к перенесённой базе в Database:SqlitePath и удалите Database:Engine.");
        }
        var path = GetSqlitePath(configuration);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true }.ToString();
        services.AddScoped<BudgetSaveInterceptor>();
        services.AddDbContext<CastarDbContext>((provider, options) =>
            options.UseSqlite(connectionString).AddInterceptors(provider.GetRequiredService<BudgetSaveInterceptor>()));

        services.AddScoped<IncomeWriteCommitted>(provider =>
        {
            var publisher = provider.GetRequiredService<BudgetEventPublisher>();
            return (created, affectedFrom) =>
            {
                var latest = created.Count > 0 ? created[^1] : null;
                var change = new BudgetChange(true, created.Count, latest?.Id, latest?.AddedOn, affectedFrom);
                publisher.Queue(default, change);
            };
        });
        services.AddScoped<Castar.Backend.Features.Budget.BudgetCategoryBreakdownQuery>();
        services.AddScoped<Castar.Backend.Features.Budget.BudgetOperationsQuery>();
        services.AddScoped<Castar.Backend.Features.Budget.BudgetPreviewQuery>();
        services.AddScoped<Castar.Backend.Features.Categories.CreateCategoryHandler>();
        services.AddScoped<Castar.Backend.Features.Categories.DeleteCategoryHandler>();
        services.AddScoped<Castar.Backend.Features.Categories.ListCategoriesHandler>();
        services.AddScoped<Castar.Backend.Features.Categories.UpdateCategoryHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.ApplyIncomeClassificationHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.ApplyPurchaseClassificationHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.CountUncategorizedIncomesHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.CountUncategorizedPurchasesHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.GetPendingIncomeClassificationHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.GetPendingPurchaseClassificationHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.QueueUncategorizedIncomesHandler>();
        services.AddScoped<Castar.Backend.Features.Classification.QueueUncategorizedPurchasesHandler>();
        services.AddScoped<Castar.Backend.Features.Database.CheckDatabaseHandler>();
        services.AddScoped<Castar.Backend.Features.Database.CreateDatabaseBackupHandler>();
        services.AddScoped<Castar.Backend.Features.ExchangeRates.ExchangeRateRows>();
        services.AddScoped<Castar.Backend.Features.Incomes.CreateIncomeHandler>();
        services.AddScoped<Castar.Backend.Features.Incomes.DeleteIncomeHandler>();
        services.AddScoped<Castar.Backend.Features.Incomes.GetIncomeHandler>();
        services.AddScoped<Castar.Backend.Features.Incomes.ImportTelegramIncome>();
        services.AddScoped<Castar.Backend.Features.Incomes.IncomeClassification>();
        services.AddScoped<Castar.Backend.Features.Incomes.IncomeQueries>();
        services.AddScoped<Castar.Backend.Features.Incomes.ListIncomesHandler>();
        services.AddScoped<Castar.Backend.Features.Incomes.UpdateIncomeHandler>();
        services.AddScoped<Castar.Backend.Features.LegacyImport.ApplyLegacyImportHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.AddPurchaseItemHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.CreateManualPurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.CreatePurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.DeletePurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.MergePurchasesHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.DeletePurchaseItemHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.EditPurchaseHeaderHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.EditPurchaseItemHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.GetPurchaseDetailsHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.GetPurchaseReceiptSourceHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.GetPurchaseSummariesHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.ImportTelegramPurchase>();
        services.AddScoped<Castar.Backend.Features.Purchases.ListPurchasesHandler>();
        services.AddScoped<Castar.Backend.Features.Purchases.PurchaseClassification>();
        services.AddScoped<Castar.Backend.Features.Purchases.PurchaseQueries>();
        services.AddScoped<Castar.Backend.Features.Purchases.UpdatePurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.Receipts.ReceiptRetryQueue>();
        services.AddScoped<Castar.Backend.Features.RecurringPurchases.ChangeRecurringPurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.RecurringPurchases.ListRecurringPurchasesHandler>();
        services.AddScoped<Castar.Backend.Features.RecurringPurchases.RecurringPurchaseOccurrenceProcessor>();
        services.AddScoped<Castar.Backend.Features.RecurringPurchases.SaveRecurringPurchaseHandler>();
        services.AddScoped<Castar.Backend.Features.Users.CreateUserProfileHandler>();
        services.AddScoped<Castar.Backend.Features.Users.DeleteUserProfileHandler>();
        services.AddScoped<Castar.Backend.Features.Users.GetUserAvatarHandler>();
        services.AddScoped<Castar.Backend.Features.Users.GetUserHandler>();
        services.AddScoped<Castar.Backend.Features.Users.ListUsersHandler>();
        services.AddScoped<Castar.Backend.Features.Users.UpdateUserProfileHandler>();
        services.AddScoped<Castar.Backend.Features.Users.UserQueries>();
        return services;
    }

    internal static string GetSqlitePath(IConfiguration configuration) =>
        Path.GetFullPath(configuration["Database:SqlitePath"] ?? "data/castar.sqlite", AppContext.BaseDirectory);

    public static async Task InitializeCastarDataAsync(this WebApplication app, CancellationToken cancellationToken = default)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CastarDbContext>();
        Directory.CreateDirectory(Path.GetDirectoryName(database.Database.GetDbConnection().DataSource)!);
        await CastarSqliteSchema.MigrateAsync(database, cancellationToken);
    }
}
