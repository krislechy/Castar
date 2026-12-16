using System.Security.Cryptography;
using System.Text;
using Castar.Backend.Features.Purchases;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.Receipts;


/// <summary>
/// Owns the persistent receipt retry state, including the atomic purchase/result commit.
/// A worker keeps this scoped instance across provider access and result delivery.
/// </summary>
public sealed class ReceiptRetryQueue
{
    private readonly CastarDbContext _db;
    private readonly ImportReceiptPurchase _import;

    public ReceiptRetryQueue(CastarDbContext db, ImportReceiptPurchase import)
    {
        _db = db;
        _import = import;
    }

    public Task<DateTime?> GetNextAttemptUtcAsync(
        string providerId,
        string source,
        CancellationToken cancellationToken)
    {
        var key = GetKey(providerId, source);
        return _db.QueuedReceipts.Where(receipt => receipt.Key == key)
            .Select(receipt => (DateTime?)receipt.NextAttemptUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> EnqueueAsync(
        ReceiptRetrySubmission request,
        DateTime attemptedUtc,
        DateTime? retryAfterUtc,
        int retryMinutes,
        CancellationToken cancellationToken)
    {
        var receipt = new QueuedReceipt
        {
            Key = GetKey(request.ProviderId, request.Source),
            ProviderId = request.ProviderId,
            Source = request.Source,
            UserId = request.UserId,
            TelegramUserId = request.TelegramUserId,
            ChatId = request.ChatId,
            MessageId = request.MessageId
        };
        receipt.LastAttemptUtc = attemptedUtc;
        receipt.NextAttemptUtc = retryAfterUtc ?? attemptedUtc;
        receipt.ScheduledRetryMinutes = retryMinutes;
        receipt.RetryAfterUtc = retryAfterUtc;

        _db.QueuedReceipts.Add(receipt);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteExtendedErrorCode: 1555 })
        {
            return false;
        }
    }

    public Task SetAcknowledgementAsync(
        string providerId,
        string source,
        int messageId,
        CancellationToken cancellationToken)
    {
        var key = GetKey(providerId, source);
        return _db.QueuedReceipts.Where(receipt => receipt.Key == key)
            .ExecuteUpdateAsync(receipts => receipts.SetProperty(receipt => receipt.AcknowledgementMessageId, messageId), cancellationToken);
    }

    public async Task ReconcileScheduleAsync(int retryMinutes, CancellationToken cancellationToken)
    {
        var reschedule = await _db.QueuedReceipts.Where(receipt => receipt.Result == null && receipt.ScheduledRetryMinutes != retryMinutes)
            .ToListAsync(cancellationToken);
        foreach (var pending in reschedule)
        {
            if (pending.NextAttemptUtc == pending.LastAttemptUtc)
            {
                pending.ScheduledRetryMinutes = retryMinutes;
                continue;
            }

            Schedule(pending, pending.LastAttemptUtc, pending.RetryAfterUtc, retryMinutes);
        }

        if (reschedule.Count > 0)
        {
            await _db.SaveChangesAsync(cancellationToken);
            _db.ChangeTracker.Clear();
        }
    }

    public Task<QueuedReceipt?> GetNextAsync(bool importEnabled, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? excludedKeys = null, bool telegramEnabled = true)
    {
        var candidates = _db.QueuedReceipts.Where(candidate => importEnabled || candidate.Result != null);
        if (!telegramEnabled)
        {
            candidates = candidates.Where(candidate => candidate.ChatId == 0);
        }

        if (excludedKeys is { Count: > 0 })
        {
            candidates = candidates.Where(candidate => !excludedKeys.Contains(candidate.Key));
        }
        return candidates.OrderBy(candidate => candidate.NextAttemptUtc).ThenBy(candidate => candidate.Key)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<QueuedReceipt?> FindAsync(string key, CancellationToken token) =>
        _db.QueuedReceipts.SingleOrDefaultAsync(receipt => receipt.Key == key, token);

    public Task DeferFailedAttemptAsync(string key, DateTime nextAttemptUtc, CancellationToken token) =>
        _db.QueuedReceipts.Where(receipt => receipt.Key == key)
            .ExecuteUpdateAsync(setters => setters.SetProperty(receipt => receipt.NextAttemptUtc, nextAttemptUtc), token);

    public Task<string?> GetRegisteredOwnerNameAsync(
        QueuedReceipt receipt,
        CancellationToken cancellationToken) => _db.Users.AsNoTracking()
            .Where(user => user.Id == receipt.UserId && (receipt.ChatId == 0 || user.TelegramId == receipt.TelegramUserId))
            .Select(user => user.Name)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task SetFailureAsync(QueuedReceipt receipt, string result, CancellationToken cancellationToken)
    {
        receipt.Result = result;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task RescheduleAsync(
        QueuedReceipt receipt,
        DateTime attemptedUtc,
        DateTime? retryAfterUtc,
        int retryMinutes,
        CancellationToken cancellationToken)
    {
        Schedule(receipt, attemptedUtc, retryAfterUtc, retryMinutes);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task CompleteImportAsync(
        QueuedReceipt receipt,
        Purchase purchase,
        string providerId,
        string receiptId,
        string successResult,
        CancellationToken cancellationToken)
    {
        purchase.UserId = receipt.UserId;
        receipt.Result = successResult;
        // The importer uses this same scoped context. Its save commits the purchase and queue result together.
        var imported = await _import.AddForOwnerAsync(purchase, providerId, receiptId, cancellationToken);
        if (imported is null)
        {
            receipt.Result = "Этот чек уже добавлен.";
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task CompleteDeliveryAsync(
        QueuedReceipt receipt,
        DateTime nowUtc,
        TimeSpan? retry,
        CancellationToken cancellationToken)
    {
        if (retry is { } delay)
        {
            receipt.NextAttemptUtc = nowUtc.Add(delay);
        }
        else
        {
            _db.QueuedReceipts.Remove(receipt);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private static void Schedule(
        QueuedReceipt receipt,
        DateTime attemptedUtc,
        DateTime? retryAfterUtc,
        int interval)
    {
        receipt.LastAttemptUtc = attemptedUtc;
        receipt.ScheduledRetryMinutes = interval;
        receipt.RetryAfterUtc = retryAfterUtc;
        var configured = attemptedUtc.AddMinutes(interval);
        receipt.NextAttemptUtc = retryAfterUtc is { } limit && limit > configured ? limit : configured;
    }

    public static string GetKey(
        string providerId,
        string source) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(providerId, "\0", source.Trim()))));
}
