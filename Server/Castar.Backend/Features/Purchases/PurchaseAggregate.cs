using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using Castar.Models.SettingsModel;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Castar.Backend.Features.Purchases;

internal static class PurchaseAggregate
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
    internal static PurchaseMutationResult ResolveItemCurrency(
        Purchase purchase,
        Item? item,
        string? input,
        ManualCurrencySettings? policy,
        bool supportsItemCurrency,
        bool fiscal,
        out string? storedCurrency)
    {
        storedCurrency = item?.Currency;
        if (!supportsItemCurrency && (input is not null || purchase.HasMultipleCurrencies()))
        {
            return PurchaseMutationResult.UnsupportedItemCurrency;
        }

        if (input is null)
        {
            return PurchaseMutationResult.Applied;
        }

        var code = ManualCurrencySettings.NormalizeCode(input);
        if (code is null)
        {
            return PurchaseMutationResult.InvalidCurrency;
        }

        if (fiscal)
        {
            if (code != FiscalCurrency(purchase))
            {
                return PurchaseMutationResult.FiscalCurrency;
            }

            storedCurrency = item is null ? code : storedCurrency;
            return PurchaseMutationResult.Applied;
        }

        if (code != (item is null ? purchase.Currency : item.Currency) && !(policy ?? ManualCurrencySettings.Default).Allows(code))
        {
            return PurchaseMutationResult.InvalidCurrency;
        }

        if (item is null || code != item.Currency)
        {
            storedCurrency = code;
        }

        return PurchaseMutationResult.Applied;
    }

    internal static void TrackNewPurchase(CastarDbContext _db, Purchase purchase)
    {
        if (purchase.MessageId != 0)
        {
            purchase.TelegramOriginUserId ??= purchase.UserId;
        }

        var currency = ManualCurrencySettings.NormalizeCode(purchase.Currency);
        _db.Entry(purchase).State = EntityState.Added;
        if (purchase.Adjustment is { } adjustment)
        {
            adjustment.PurchaseId = purchase.Id;
            _db.Entry(adjustment).State = EntityState.Added;
        }

        var index = 0;
        foreach (var item in purchase.Items)
        {
            item.PurchaseId = purchase.Id;
            item.Purchase = purchase;
            item.Currency ??= currency;
            _db.Entry(item).State = EntityState.Added;
            _db.Entry(item).Property<int?>(CastarDbContext.LineNumber).CurrentValue = index++;
        }
    }

    internal static void ThrowIfFiscal(CastarDbContext db, Purchase purchase)
    {
        if (IsFiscal(db, purchase))
        {
            throw new InvalidOperationException("Позиции фискального чека нельзя редактировать вручную.");
        }
    }

    internal static bool IsFiscalReceipt(Purchase purchase) => purchase.RawData is not null || purchase.ReceiptDate is not null || purchase.OriginalReceiptSnapshot is not null;
    internal static bool IsFiscal(
        CastarDbContext db,
        Purchase purchase) => IsFiscalReceipt(purchase) || db.Entry(purchase).Property<byte[]>(CastarDbContext.ReceiptKey).CurrentValue is not null;

    internal static bool CanMerge(Purchase purchase) =>
        purchase.IsManual && !IsFiscalReceipt(purchase) && !HasReceiptSource(purchase) && purchase.Adjustment is null;

    internal static string? FiscalCurrency(Purchase purchase) => FiscalReceiptSnapshot.Read(purchase.OriginalReceiptSnapshot)?.Currency ?? purchase.Currency;
    internal static void PreserveOriginalReceipt(Purchase purchase)
    {
        purchase.OriginalReceiptSnapshot ??= FiscalReceiptSnapshot.Capture(purchase);
    }

    internal static string? DecodeLegacySource(byte[]? rawData)
    {
        if (rawData is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            var decoded = StrictUtf8.GetString(rawData.AsSpan().TrimEnd((byte)0));
            return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    internal static bool IsDuplicateReceipt(Exception? exception) => exception is SqliteException { SqliteExtendedErrorCode: 2067 } sqlite && sqlite.Message.Contains("Purchases.ReceiptKey", StringComparison.Ordinal);
    internal static byte[] PadRawData(byte[] rawData)
    {
        // Historical binary(100) values contain right padding.
        if (rawData.Length > 100)
        {
            throw new ArgumentException("Длина исходного формата чека превышает 100 байт.", nameof(rawData));
        }

        var padded = new byte[100];
        rawData.AsSpan().CopyTo(padded);
        return padded;
    }

    internal static bool HasReceiptSource(Purchase purchase) => !string.IsNullOrWhiteSpace(purchase.ReceiptSource) || DecodeLegacySource(purchase.RawData) is not null;
}
