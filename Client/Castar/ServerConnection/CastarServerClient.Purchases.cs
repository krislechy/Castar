using Castar.Api;
using Castar.Models.DataBase;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    public async Task<PurchaseDto[]> GetPurchasesAsync(DateTime start, DateTime finish, CancellationToken cancellationToken = default)
    {
        var purchases = await SendAsync<PurchaseDto[]>(HttpMethod.Get, $"api/purchases?{DateQuery(start, finish)}",
            cancellationToken: cancellationToken);
        return purchases.Select(DisplayPurchase).ToArray();
    }

    internal async Task<PurchaseDto[]> GetPurchaseSummariesAsync(DateTime start, DateTime finish,
        CancellationToken token, bool requireCategoryCoverage = false)
    {
        PurchaseDto[] summaries;
        try
        {
            summaries = await SendAsync<PurchaseDto[]>(HttpMethod.Get, $"api/purchases/summary?{DateQuery(start, finish)}",
                cancellationToken: token);
        }
        catch (HttpRequestException error) when (MissingRoute(error))
        {
            return await GetPurchasesAsync(start, finish, token);
        }
        if (requireCategoryCoverage && summaries.Any(row => row.ItemsDeferred && row.HasUncategorizedItems is null))
        {
            return await GetPurchasesAsync(start, finish, token);
        }

        return summaries.Select(DisplayPurchase).ToArray();
    }

    internal async Task<PurchaseDto> GetPurchaseDetailsAsync(Guid id, CancellationToken token) =>
        DisplayPurchase(await SendAsync<PurchaseDto>(HttpMethod.Get, $"api/purchases/{id:D}", cancellationToken: token));

    private PurchaseDto DisplayPurchase(PurchaseDto purchase) => purchase with
    {
        RateDate = purchase.RateDate ?? purchase.ReceiptDate ??
                (purchase.AddedOn is { } original ? DateOnly.FromDateTime(original) : null),
        AddedOn = DisplayOperationDate(purchase.AddedOn, purchase.AddedOnUtc)
    };

    public Task<bool> EditPurchaseAsync(Guid purchaseId, long revision, PurchaseWriteDto purchase,
        CancellationToken cancellationToken = default) =>
        SendMutationAsync(HttpMethod.Put, FormattableString.Invariant($"api/purchases/{purchaseId:D}?revision={revision}"),
            cancellationToken, WritePurchaseTime(purchase));

    public Task<bool> CreatePurchaseAsync(PurchaseCreateDto draft, CancellationToken cancellationToken) =>
        SendMutationAsync(HttpMethod.Post, "api/purchases", cancellationToken,
            draft with
            {
                Purchase = WritePurchaseTime(draft.Purchase)
            });

    public Task<bool> AddPurchaseItemAsync(Guid purchaseId, long revision, PurchaseItemWriteDto item,
        CancellationToken cancellationToken) =>
        SendMutationAsync(HttpMethod.Post, FormattableString.Invariant($"api/purchases/{purchaseId:D}/items?revision={revision}"),
            cancellationToken, item);

    public Task<bool> EditPurchaseItemAsync(Guid purchaseId, Guid itemId, long revision, PurchaseItemWriteDto item,
        CancellationToken cancellationToken = default) =>
        SendMutationAsync(HttpMethod.Put, FormattableString.Invariant($"api/purchases/{purchaseId:D}/items/{itemId:D}?revision={revision}"),
            cancellationToken, item);

    public Task<bool> DeletePurchaseAsync(Guid id, long revision, CancellationToken cancellationToken = default) =>
        DeleteAsync(FormattableString.Invariant($"api/purchases/{id:D}?revision={revision}"), cancellationToken);

    public Task<bool> MergePurchasesAsync(Guid targetId, IReadOnlyList<PurchaseRevisionDto> selection, CancellationToken cancellationToken) =>
        SendMutationAsync(HttpMethod.Post, $"api/purchases/{targetId:D}/merge", cancellationToken, selection);

    public Task<bool> DeletePurchaseItemAsync(Guid purchaseId, Guid itemId, long revision,
        CancellationToken cancellationToken = default) =>
        DeleteAsync(FormattableString.Invariant($"api/purchases/{purchaseId:D}/items/{itemId:D}?revision={revision}"), cancellationToken);

    public async Task<PurchaseReceiptSourceDto?> GetPurchaseReceiptSourceAsync(Guid purchaseId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await SendAsync<PurchaseReceiptSourceDto>(HttpMethod.Get, $"api/purchases/{purchaseId:D}/receipt-source",
                cancellationToken: cancellationToken);
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private PurchaseWriteDto WritePurchaseTime(PurchaseWriteDto draft)
    {
        var instant = draft.AddedOnUtc?.UtcDateTime ?? ReadSelectedTime(draft.AddedOn);
        return draft with
        {
            AddedOn = BudgetTime.InZone(instant, BudgetTime.Belgrade),
            AddedOnUtc = instant
        };
    }
}
