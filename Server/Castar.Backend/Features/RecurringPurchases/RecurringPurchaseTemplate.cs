using System.Text.Json;
using Castar.Api;
using Castar.Backend.Persistence;
using Castar.Models.DataBase;
using Microsoft.EntityFrameworkCore;

namespace Castar.Backend.Features.RecurringPurchases;

public static class RecurringPurchaseTemplate
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Serialize(RecurringPurchaseWriteDto schedule) => JsonSerializer.Serialize(schedule, Json);
    public static RecurringPurchaseWriteDto Read(RecurringPurchase row) => JsonSerializer.Deserialize<RecurringPurchaseWriteDto>(row.ScheduleJson, Json) ?? throw new JsonException("Расписание отсутствует.");
    public static RecurringPurchaseWriteDto RemoveDeletedCategories(
        RecurringPurchaseWriteDto schedule,
        IReadOnlySet<Guid> categories) => schedule with
        {
            Template = schedule.Template with
            {
                Items = schedule.Template.Items.Select(item => item.Category?.Id is { } id && !categories.Contains(id) ? item with { Category = null } : item).ToArray()
            }
        };
    public static Task<HashSet<Guid>> GetCategoryIdsAsync(
        CastarDbContext db,
        IEnumerable<PurchaseItemWriteDto> items,
        CancellationToken token)
    {
        var ids = items.Select(item => item.Category?.Id).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0)
        {
            return Task.FromResult(new HashSet<Guid>());
        }

        var categories = db.BudgetCategories.Where(category => category.Kind == BudgetEvents.Purchase);
        if (ids.Length <= 250)
        {
            categories = categories.Where(category => ids.Contains(category.Id));
        }

        return categories.Select(category => category.Id).ToHashSetAsync(token);
    }

    public static RecurringPurchaseDto ToDto(
        RecurringPurchase row,
        RecurringPurchaseWriteDto schedule) => new(row.Id, schedule with
        {
            SendTelegramNotification = schedule.SendTelegramNotification ?? true
        }, !row.IsPaused && row.NextRunUtc is { } due ? new DateTimeOffset(BudgetTime.AsUtc(due)) : null, row.IsPaused, row.Revision)
        {
            RetryAfterUtc = !row.IsPaused && row.RetryAfterUtc is { } retry ? new DateTimeOffset(BudgetTime.AsUtc(retry)) : null
        };
}
