using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using static Castar.Backend.Features.Purchases.PurchaseAggregate;

namespace Castar.Backend.Features.Purchases;

public sealed class ImportReceiptPurchase
{
    private readonly CastarDbContext _db;

    public ImportReceiptPurchase(CastarDbContext db)
    {
        _db = db;
    }

    internal async Task<Purchase?> AddForOwnerAsync(
        Purchase purchase, string provider, string receiptId, CancellationToken cancellationToken)
    {
        purchase.AddedOn ??= DateTime.UtcNow;
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptId);
        if (purchase.RawData is { Length: > 100 } && purchase.ReceiptSource is not null)
        {
            // The legacy column cannot contain long QR codes. The full source and receipt key still persist.
            purchase.RawData = null;
        }

        if (purchase.RawData is { Length: > 0 } rawData)
        {
            purchase.RawData = PadRawData(rawData);
            if (await _db.Purchases.AnyAsync(x => x.RawData == purchase.RawData, cancellationToken))
            {
                return null;
            }
        }

        var key = SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(provider, "\0", receiptId)));
        purchase.PreserveImportedTotal();
        TrackNewPurchase(_db, purchase);
        _db.Entry(purchase).Property<byte[]>(CastarDbContext.ReceiptKey).CurrentValue = key;
        PreserveOriginalReceipt(purchase);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return purchase;
        }
        catch (DbUpdateException exception) when (IsDuplicateReceipt(exception.InnerException))
        {
            // A Telegram update may contain several receipts. Drop only the failed insert.
            foreach (var item in purchase.Items.ToArray())
            {
                _db.Entry(item).State = EntityState.Detached;
            }

            if (purchase.Adjustment is { } adjustment)
            {
                _db.Entry(adjustment).State = EntityState.Detached;
            }

            _db.Entry(purchase).State = EntityState.Detached;
            return null;
        }
    }
}
