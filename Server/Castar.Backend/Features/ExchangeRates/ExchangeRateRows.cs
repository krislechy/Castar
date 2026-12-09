using System.Text.Json;
using Castar.Api;
using Castar.Backend.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.ExchangeRates;
/// <summary>Reads exact currency/date keys and preserves better historical quotations when merging updates.</summary>
public sealed class ExchangeRateRows
{
    private readonly CastarDbContext database;

    public ExchangeRateRows(CastarDbContext database)
    {
        this.database = database;
    }

    public async Task<Dictionary<(string Currency, DateOnly Date), ExchangeRateEntry>> ReadAsync(
        string target,
        CurrencyRateKeyDto[] keys,
        bool track,
        CancellationToken token)
    {
        database.Database.SetCommandTimeout(2);
        var requested = JsonSerializer.Serialize(keys.Distinct().Select(key => new { key.Currency, key.Date }));
        // Seek each composite key instead of scanning unrelated cached dates.
        IQueryable<ExchangeRateEntry> query = database.ExchangeRates.FromSql($"""
            SELECT rate.*
            FROM json_each({requested}) AS requested
            CROSS JOIN "ExchangeRates" AS rate
            WHERE rate."Target" = {target}
              AND rate."Source" = json_extract(requested.value, '$.Currency')
              AND rate."Date" = json_extract(requested.value, '$.Date')
            """);
        if (!track)
        {
            query = query.AsNoTracking();
        }

        return await query.ToDictionaryAsync(row => (row.Source, row.Date), token);
    }

    public async Task<IReadOnlyList<CurrencyRateKeyDto>> MergeAsync(
        string target,
        Dictionary<(string Currency, DateOnly Date), ExchangeRateEntry> rows,
        IEnumerable<CurrencyRateDto> quotes,
        CancellationToken token)
    {
        var rejected = new List<CurrencyRateKeyDto>();
        var now = DateTime.UtcNow;
        foreach (var quote in quotes)
        {
            if (!rows.TryGetValue((quote.Currency, quote.Date), out var row))
            {
                row = new ExchangeRateEntry
                {
                    Source = quote.Currency,
                    Target = target,
                    Date = quote.Date
                };
                rows.Add((row.Source, row.Date), row);
                database.ExchangeRates.Add(row);
            }
            else if (IsUsable(row) && row.QuotedOn > quote.QuotedOn)
            {
                rejected.Add(new CurrencyRateKeyDto(quote.Currency, quote.Date));
                continue;
            }

            row.QuotedOn = quote.QuotedOn;
            row.Rate = quote.Rate;
            row.RetrievedUtc = now;
        }

        if (database.ChangeTracker.HasChanges())
        {
            await database.SaveChangesAsync(token);
        }

        return rejected;
    }

    public static bool IsUsable(ExchangeRateEntry row)
    {
        return row.Rate > 0 && row.Date.DayNumber - row.QuotedOn.DayNumber is >= 0 and <= 7;
    }
}
