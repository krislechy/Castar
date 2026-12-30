using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Backend.Features.Shared;
using Castar.Models.DataBase;
using Castar.Models.SettingsModel;
using Microsoft.EntityFrameworkCore;
using TimeZoneConverter;
using static Castar.Backend.Features.Shared.ApiInput;
using static Castar.Backend.Features.Purchases.PurchaseModel;
using static Castar.Backend.Features.RecurringPurchases.RecurringPurchaseRules;

namespace Castar.Backend.Features.RecurringPurchases;

public sealed class SaveRecurringPurchaseHandler
{
    private readonly CastarDbContext db;
    private readonly SettingsModel settings;
    private readonly TimeProvider clock;
    private readonly IRecurringPurchaseChanges scheduler;

    public SaveRecurringPurchaseHandler(
        CastarDbContext db,
        SettingsModel settings,
        TimeProvider clock,
        IRecurringPurchaseChanges scheduler)
    {
        this.db = db;
        this.settings = settings;
        this.clock = clock;
        this.scheduler = scheduler;
    }

    public async Task<FeatureResult> HandleAsync(
        Guid id,
        long? revision,
        RecurringPurchaseWriteDto input,
        bool supportsItemCurrency,
        CancellationToken token)
    {
        if (id == Guid.Empty || input.Template is not { Purchase: { } header, Items: { Length: > 0 and <= 250 } items })
        {
            return InvalidInput("Укажите покупку с 1–250 товарами.");
        }

        if (!supportsItemCurrency && items.Any(item => item?.Currency is not null))
        {
            return ItemCurrencyClientRequired();
        }

        if (header.UserId is not { } owner || owner == Guid.Empty)
        {
            return InvalidInput("Выберите существующего пользователя.");
        }

        if (!Enum.IsDefined(input.Frequency))
        {
            return InvalidInput("Выберите период повторения.");
        }

        string? canonicalZone = null;
        if (input.ZoneRuleId is null && input.UtcOffsetMinutes is null && !string.IsNullOrWhiteSpace(input.TimeZoneId))
        {
            canonicalZone = TimeZoneInfo.TryConvertWindowsIdToIanaId(input.TimeZoneId, out var iana) || TZConvert.TryWindowsToIana(input.TimeZoneId, out iana) ? iana : input.TimeZoneId;
        }

        if (!RecurringPurchaseTime.TryResolve(input with
        {
            TimeZoneId = canonicalZone
        }, out var zone))
        {
            return InvalidInput("Выберите доступный часовой пояс или смещение UTC от −14:00 до +14:00.");
        }

        if (ValidatePurchase(header) is { } invalidHeader)
        {
            return invalidHeader;
        }

        foreach (var item in items)
        {
            if (item is null)
            {
                return InvalidInput("Заполните данные товара.");
            }

            if (ValidatePurchaseItem(item) is { } invalidItem)
            {
                return invalidItem;
            }
        }

        var localStart = DateTime.SpecifyKind(header.AddedOn, DateTimeKind.Unspecified);
        var policy = settings.ManualCurrencies;
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var existing = await db.RecurringPurchases.FindAsync([id], token);
        var previous = existing is null ? null : RecurringPurchaseTemplate.Read(existing);
        if (!supportsItemCurrency && previous is not null && ContainsForeignItemCurrency(previous.Template))
        {
            return ItemCurrencyClientRequired();
        }

        var previousHeaderCurrency = previous?.Template.Purchase.Currency;
        var itemsOnly = header.Currency is null && previousHeaderCurrency is null && (items.Any(item => item.Currency is not null) || previous is not null && ContainsForeignItemCurrency(previous.Template));
        string? currency = null;
        if (!itemsOnly)
        {
            currency = header.Currency is null ? previousHeaderCurrency ?? policy.DefaultCurrency : ManualCurrencySettings.NormalizeCode(header.Currency);
        }

        if (previous is not null && ContainsForeignItemCurrency(previous.Template) && currency != previousHeaderCurrency)
        {
            return InvalidInput("Для этой подписки валюту можно изменить в товарах.");
        }

        var normalizedItems = new PurchaseItemWriteDto[items.Length];
        for (var index = 0; index < items.Length; index++)
        {
            var itemCurrency = ManualCurrencySettings.NormalizeCode(items[index].Currency);
            if (items[index].Currency is not null && itemCurrency is null)
            {
                return InvalidManualCurrency(policy);
            }

            string? normalizedCurrency;
            if (itemsOnly)
            {
                normalizedCurrency = itemCurrency ?? policy.DefaultCurrency;
            }
            else
            {
                normalizedCurrency = itemCurrency == currency ? null : itemCurrency;
            }

            normalizedItems[index] = items[index] with
            {
                Currency = normalizedCurrency
            };
        }

        var schedule = input with
        {
            TimeZoneId = canonicalZone,
            UtcOffsetMinutes = input.ZoneRuleId is null ? input.UtcOffsetMinutes : (int)zone.GetUtcOffset(localStart)
            .TotalMinutes,
            SendTelegramNotification = (input.SendTelegramNotification ?? previous?.SendTelegramNotification) == false ? false : null,
            Template = new(id, header with
            {
                Currency = currency,
                IsTechnical = header.IsTechnical ?? previous?.Template.Purchase.IsTechnical,
                AddedOn = localStart,
                AddedOnUtc = null
            }, normalizedItems)
        };
        var json = RecurringPurchaseTemplate.Serialize(schedule);
        if (revision is { } expected)
        {
            if (existing is null)
            {
                return FeatureResults.NotFound();
            }

            if (existing.Revision != expected || expected == long.MaxValue)
            {
                return RecurringPurchaseConflict();
            }
        }
        else if (existing is not null)
        {
            return existing.ScheduleJson == json ? FeatureResults.Ok(RecurringPurchaseTemplate.ToDto(existing, schedule)) : RecurringPurchaseConflict();
        }

        if (!itemsOnly && (currency is null || !policy.Allows(currency) && currency != previousHeaderCurrency))
        {
            return InvalidManualCurrency(policy);
        }

        var previousItems = previous?.Template.Items ?? [];
        for (var index = 0; index < normalizedItems.Length; index++)
        {
            var itemCurrency = normalizedItems[index].Currency;
            if (itemCurrency is not null && !policy.Allows(itemCurrency) && (index >= previousItems.Length || previousItems[index].Currency != itemCurrency))
            {
                return InvalidManualCurrency(policy);
            }
        }

        if (!await db.Users.AnyAsync(user => user.Id == owner, token))
        {
            return InvalidInput("Выберите существующего пользователя.");
        }

        var categories = await RecurringPurchaseTemplate.GetCategoryIdsAsync(db, items, token);
        if (items.Any(item => item.Category?.Id is { } id && !categories.Contains(id)))
        {
            return InvalidInput("Выберите существующие категории расходов.");
        }

        var changedAnchorOrFrequency = previous is null || previous.Frequency != schedule.Frequency || previous.Template.Purchase.AddedOn != localStart;
        var row = existing ?? new RecurringPurchase
        {
            Id = id
        };
        if (changedAnchorOrFrequency)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var today = BudgetTime.InZone(now, zone).Date;
            if (localStart < today || RecurringPurchaseCalendar.GetUtc(localStart, input.Frequency, zone, 0) is not { } next)
            {
                return InvalidInput("Первая покупка должна быть запланирована на сегодня или на будущую дату.");
            }

            var minimum = existing?.LastRunUtc is { } previousRun && BudgetTime.InZone(previousRun, zone)
                .Date == localStart.Date ? 1 : 0;
            row.NextOccurrence = existing is null ? 0 : RecurringPurchaseCalendar.FirstAfter(localStart, input.Frequency, zone, now, minimum);
            row.NextRunUtc = row.NextOccurrence == 0 ? next : RecurringPurchaseCalendar.GetUtc(localStart, input.Frequency, zone, row.NextOccurrence);
        }
        else if (previous!.TimeZoneId != schedule.TimeZoneId || previous.ZoneRuleId != schedule.ZoneRuleId || schedule.ZoneRuleId is null && previous.UtcOffsetMinutes != schedule.UtcOffsetMinutes)
        {
            row.NextRunUtc = RecurringPurchaseCalendar.GetUtc(localStart, input.Frequency, zone, row.NextOccurrence);
        }

        row.UserId = owner;
        row.ScheduleJson = json;
        ResetRetry(row);
        if (existing is null)
        {
            db.RecurringPurchases.Add(row);
        }
        else
        {
            row.Revision++;
        }

        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        scheduler.Changed();
        return FeatureResults.Ok(RecurringPurchaseTemplate.ToDto(row, schedule));
    }
}
