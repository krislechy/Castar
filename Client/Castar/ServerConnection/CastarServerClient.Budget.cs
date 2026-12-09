using Castar.Api;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Castar.ServerConnection;

public sealed partial class CastarServerClient
{
    internal async Task<BudgetOperationDto[]> GetBudgetOperationsAsync(DateTime start, DateTime finish, CancellationToken token,
        bool includeOpening = true)
    {
        try
        {
            var includesOpening = false;
            var rows = await SendAsync<BudgetOperationDto[]>(HttpMethod.Get,
                $"api/budget/operations?{DateQuery(start, finish)}&includeOpening={includeOpening.ToString().ToLowerInvariant()}", cancellationToken: token,
                observeResponse: response => includesOpening = response.Headers.TryGetValues("X-Castar-Budget-Opening", out var values)
                    && values.Contains("1"));
            if (!includeOpening || includesOpening || start == DateTime.MinValue)
            {
                return rows;
            }

            // Older servers ignore includeOpening. Their existing lightweight endpoint still supplies history.
            var history = await SendAsync<BudgetOperationDto[]>(HttpMethod.Get,
                $"api/budget/operations?{DateQuery(DateTime.MinValue, finish)}", cancellationToken: token);
            return MarkOpening(history);
        }
        catch (HttpRequestException error) when (MissingRoute(error))
        {
            var historyStart = includeOpening ? DateTime.MinValue : start;
            var incomes = GetIncomeRowsAsync(historyStart, finish, token);
            var purchases = SendAsync<PurchaseDto[]>(HttpMethod.Get, $"api/purchases?{DateQuery(historyStart, finish)}",
                cancellationToken: token);
            await Task.WhenAll(incomes, purchases);
            return MarkOpening((await incomes).Select(row => new BudgetOperationDto(true, row.Currency, row.Sum,
                    row.AddedOnUtc ?? ReadLegacyDate(row.AddedOn), row.RateDate ?? DateOnly.FromDateTime(row.AddedOn)))
                .Concat((await purchases).SelectMany(row =>
                    (row.AmountsByCurrency ?? [new(row.TotalSum, row.Currency)]).Select(amount => new BudgetOperationDto(false, amount.Currency, amount.Amount,
                    row.AddedOnUtc ?? (row.AddedOn is { } date ? ReadLegacyDate(date) : null),
                    row.RateDate ?? row.ReceiptDate ?? (row.AddedOn is { } legacy ? DateOnly.FromDateTime(legacy) : null),
                    row.ReceiptDate)))).ToArray());
        }

        BudgetOperationDto[] MarkOpening(BudgetOperationDto[] rows)
        {
            var first = PeriodBoundary(start, 1);
            return rows.Select(row => row.AddedOnUtc is { } instant && instant.UtcDateTime < first
                ? row with
                {
                    IsOpening = true,
                    OpeningCount = 1
                } : row).ToArray();
        }
    }

    internal Task<BudgetCategoryAmountDto[]> GetBudgetCategoryAmountsAsync(DateTime start, DateTime finish,
        CancellationToken token)
    {
        var period = GetUtcPeriod(start, finish);
        return SendAsync<BudgetCategoryAmountDto[]>(HttpMethod.Get,
            $"api/budget/category-breakdown?{ExclusiveUtcRange(period.StartUtc, period.EndUtc)}", cancellationToken: token);
    }

    internal Task<CurrencyRateDto[]> GetExchangeRatesAsync(string target, CurrencyRateKeyDto[] rates,
        CancellationToken cancellationToken) =>
        SendAsync<CurrencyRateDto[]>(HttpMethod.Post, "api/exchange-rates",
            new CurrencyRateQueryDto(target, rates), cancellationToken);

    public async Task<IReadOnlyList<BudgetCategoryDto>> GetBudgetCategoriesAsync(CancellationToken token = default) =>
        await SendAsync<BudgetCategoryDto[]>(HttpMethod.Get, "api/categories", cancellationToken: token).ConfigureAwait(false);

    public Task<BudgetCategoryDto> AddBudgetCategoryAsync(string kind, string name, CancellationToken token = default) =>
        AddBudgetCategoryAsync(new BudgetCategoryWriteDto(kind, name), token);

    public Task<BudgetCategoryDto> AddBudgetCategoryAsync(BudgetCategoryWriteDto category, CancellationToken token = default) =>
        SendAsync<BudgetCategoryDto>(HttpMethod.Post, "api/categories", category, token, readProblemDetails: true);

    public Task<BudgetCategoryDto> UpdateCategoryAsync(Guid id, BudgetCategoryWriteDto category,
        CancellationToken token = default) => SendAsync<BudgetCategoryDto>(HttpMethod.Put, $"api/categories/{id:D}",
            category, token, readProblemDetails: true);

    internal Task<bool> DeleteBudgetCategoryAsync(Guid id, CancellationToken token) =>
        DeleteAsync($"api/categories/{id:D}", token);

    internal async Task<IReadOnlyList<BudgetCategoryDto>?> GetOperationCategoriesAsync(string kind, CancellationToken token = default)
    {
        try
        {
            var categories = await GetBudgetCategoriesAsync(token).ConfigureAwait(false);
            return categories.Where(category => category.Kind == kind).ToArray();
        }
        catch (Exception error) when (!token.IsCancellationRequested && IsConnectionError(error))
        {
            // The optional catalog must not block a financial edit or clear its category.
            return null;
        }
    }
}
