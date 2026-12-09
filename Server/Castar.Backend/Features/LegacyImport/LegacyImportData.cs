using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Castar.Models.DataBase;

namespace Castar.Backend.Features.LegacyImport;

public sealed class LegacyImportData
{
    public const string Currency = "RUB";
    public static readonly DateTime StartOf2026Utc = BudgetTime.FromLocal(new DateTime(2026, 1, 1), BudgetTime.Belgrade);
    private readonly Income[] incomes;
    private readonly Purchase[] purchases;
    private readonly Dictionary<Guid, long> ownerIds;
    private LegacyImportData(
        Income[] incomes,
        Purchase[] purchases,
        Dictionary<Guid, long> ownerIds,
        ArchiveSummary summary)
    {
        this.incomes = incomes;
        this.purchases = purchases;
        this.ownerIds = ownerIds;
        Summary = summary;
        Dates = incomes.Select(entry => entry.RateDate!.Value)
            .Concat(purchases.Select(entry => entry.RateDate!.Value))
            .Distinct()
            .Order()
            .ToArray();
    }

    internal Income[] Incomes => incomes;
    internal Purchase[] Purchases => purchases;
    internal IReadOnlyDictionary<Guid, long> OwnerIds => ownerIds;
    public DateOnly[] Dates
    {
        get;
    }
    public ArchiveSummary Summary
    {
        get;
    }

    public static LegacyImportData Prepare(Archive archive)
    {
        if (archive.Format != 1 || archive.ArchiveSha256 is not { Length: 64 } || !archive.ArchiveSha256.All(Uri.IsHexDigit) || archive.HistoryTransactionCount < 0)
        {
            throw new InvalidDataException("Unexpected archive export version or fingerprint.");
        }

        ValidateIds(archive.Incomes, "income", row => row.Id);
        ValidateIds(archive.Purchases, "purchase", row => row.Id);
        ValidateIds(archive.Items, "item", row => row.Id);
        var purchaseIds = archive.Purchases.Select(purchase => purchase.Id).ToHashSet();
        foreach (var item in archive.Items)
        {
            if (!purchaseIds.Contains(item.PurchaseId) || !double.IsFinite(item.Quantity) || item.Quantity <= 0)
            {
                throw new InvalidDataException($"Invalid purchase or quantity for archive item {item.Id}.");
            }
        }

        var telegramIds = archive.Purchases.Select(row => row.TelegramId)
            .Concat(archive.Incomes.Select(row => row.TelegramId))
            .Distinct()
            .ToArray();
        if (telegramIds.Any(id => id <= 0))
        {
            throw new InvalidDataException("An archived operation does not have a valid Telegram owner.");
        }

        var items = archive.Items.OrderBy(row => row.Id).ToLookup(row => row.PurchaseId);
        var moscow = TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow");
        var ambiguous = new List<string>();
        var incomes = archive.Incomes.Select(row => new Income { Id = StableId("income", row.Id), UserId = StableId("owner", row.TelegramId), Source = Text(row.Source, "Доход", "income", row.Id), Sum = row.Amount, Currency = Currency, AddedOn = ToUtc(row.AddedOn, "income", row.Id), RateDate = DateOnly.FromDateTime(row.AddedOn) })
            .ToArray();
        var purchases = archive.Purchases.Select(row => new Purchase { Id = StableId("purchase", row.Id), UserId = StableId("owner", row.TelegramId), Name = Text(row.Name, "Покупка", "purchase", row.Id), TotalSum = row.Amount, Currency = Currency, AddedOn = ToUtc(row.AddedOn, "purchase", row.Id), RateDate = DateOnly.FromDateTime(row.AddedOn), Items = new(items[row.Id].Select(item => new Item { Id = StableId("item", item.Id), PurchaseId = StableId("purchase", row.Id), Name = Text(item.Name, "Товар", "item", item.Id), Quantity = item.Quantity, Price = item.Price, Sum = item.Amount, Currency = Currency })) })
            .ToArray();
        var summary = new ArchiveSummary(archive.ArchiveSha256, telegramIds.Length, incomes.Length, purchases.Length, archive.Items.Length, incomes.Sum(row => row.Sum), purchases.Sum(row => row.TotalSum), archive.Items.Sum(row => row.Amount), archive.HistoryTransactionCount, archive.Incomes.Count(row => string.IsNullOrWhiteSpace(row.Source)), archive.Purchases.Count(row => string.IsNullOrWhiteSpace(row.Name)), archive.Items.Count(row => string.IsNullOrWhiteSpace(row.Name)), purchases.Count(row => row.TotalSum != row.Items.Sum(item => item.Sum)), archive.Items.Count(row => Math.Abs((double)row.Amount - (double)row.Price * row.Quantity) > 0.005001), ambiguous.ToArray());
        return new(incomes, purchases, telegramIds.ToDictionary(id => StableId("owner", id)), summary);
        DateTime ToUtc(DateTime value, string kind, int id)
        {
            if (value.Kind != DateTimeKind.Unspecified || value.Year < 1900 || moscow.IsInvalidTime(value))
            {
                throw new InvalidDataException($"Invalid Moscow local time for archive {kind} {id}.");
            }

            if (!moscow.IsAmbiguousTime(value))
            {
                return TimeZoneInfo.ConvertTimeToUtc(value, moscow);
            }

            ambiguous.Add(FormattableString.Invariant($"{kind} {id}: {value:yyyy-MM-dd HH:mm:ss}"));
            return new DateTimeOffset(value, moscow.GetAmbiguousTimeOffsets(value).Max()).UtcDateTime;
        }
    }

    public void ValidateReplacement(DateTime? replaceBefore)
    {
        if (replaceBefore is not { } cutoff)
        {
            return;
        }

        if (incomes.Length == 0 || purchases.Length == 0 || incomes.Any(row => row.AddedOn >= cutoff) || purchases.Any(row => row.AddedOn is null || row.AddedOn >= cutoff))
        {
            throw new InvalidDataException("The replacement requires nonempty archive incomes and purchases dated before the cutoff.");
        }
    }

    private static string Text(string? value, string fallback, string kind, int id)
    {
        if (value?.Length > 400)
        {
            throw new InvalidDataException($"Archive {kind} {id} has a name longer than 400 characters.");
        }

        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static Guid StableId(string kind, long sourceId)
    {
        var name = string.Format(CultureInfo.InvariantCulture, "Castar:February2022Archive:v1:{0}:{1}", kind, sourceId);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(name));
        hash[6] = (byte)((hash[6] & 0xf) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    private static void ValidateIds<T>(T[]? rows, string kind, Func<T, int> id)
        where T : class
    {
        if (rows is null || rows.Any(row => row is null || id(row) <= 0) || rows.Select(id)
            .Distinct()
            .Count() != rows.Length)
        {
            throw new InvalidDataException($"Missing or duplicate archive {kind} identifiers.");
        }
    }

    public sealed record Archive(int Format, string ArchiveSha256, int HistoryTransactionCount, ArchiveIncome[] Incomes, ArchivePurchase[] Purchases, ArchiveItem[] Items);
    public sealed record ArchiveIncome(int Id, long TelegramId, DateTime AddedOn, decimal Amount, string? Source);
    public sealed record ArchivePurchase(int Id, long TelegramId, DateTime AddedOn, decimal Amount, string? Name);
    public sealed record ArchiveItem(int Id, int PurchaseId, string? Name, double Quantity, decimal Price, decimal Amount);
    public sealed record ArchiveSummary(string Sha256, int Owners, int Incomes, int Purchases, int Items, decimal IncomeTotalRub, decimal PurchaseTotalRub, decimal ItemTotalRub, int HistoryRowsOutsideBudgetModel, int MissingIncomeNames, int MissingPurchaseNames, int MissingItemNames, int PurchasesWithDifferentItemTotals, int ItemsWithDifferentCalculatedAmounts, string[] AmbiguousMoscowTimes);
    public sealed record ImportResult(int UsersAdded, int IncomesAdded, int PurchasesAdded, int ItemsAdded, int RatesWritten, int IncomesRemoved, int PurchasesRemoved, int ItemsRemoved);
}
