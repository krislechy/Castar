using Castar.Api;

namespace Castar.Server;

public static partial class CastarEndpoints
{
    private static void MapRecurringPurchases(RouteGroupBuilder api)
    {
        var schedules = api.MapGroup("/recurring-purchases");
        schedules.MapGet("", ListRecurringPurchases);
        schedules.MapGet("/notifications", (ServerSettings settings) => settings.ReadRecurringPurchaseNotifications());
        schedules.MapPut("/notifications", (RecurringPurchaseNotificationsDto input, ServerSettings settings,
            CancellationToken token) => settings.UpdateRecurringPurchaseNotificationsAsync(input, token));
        schedules.MapPost("", CreateRecurringPurchase);
        schedules.MapPut("/{id:guid}", UpdateRecurringPurchase);
        schedules.MapPost("/{id:guid}/pause", PauseRecurringPurchase);
        schedules.MapPost("/{id:guid}/resume", ResumeRecurringPurchase);
        schedules.MapPost("/{id:guid}/skip", SkipRecurringPurchase);
        schedules.MapDelete("/{id:guid}", DeleteRecurringPurchase);
    }

    private static async Task<IResult> ListRecurringPurchases(ListRecurringPurchasesHandler handler,
        HttpRequest request, CancellationToken token) =>
        (await handler.HandleAsync(SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> CreateRecurringPurchase(RecurringPurchaseWriteDto input,
        SaveRecurringPurchaseHandler handler, HttpRequest request, CancellationToken token) =>
        (await handler.HandleAsync(input.Template?.Id ?? Guid.Empty, null, input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> UpdateRecurringPurchase(Guid id, long revision, RecurringPurchaseWriteDto input,
        SaveRecurringPurchaseHandler handler, HttpRequest request, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, input, SupportsItemCurrency(request), token)).ToHttp();

    private static async Task<IResult> PauseRecurringPurchase(Guid id, long revision, ChangeRecurringPurchaseHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, RecurringPurchaseAction.Pause, token)).ToHttp();

    private static async Task<IResult> ResumeRecurringPurchase(Guid id, long revision, ChangeRecurringPurchaseHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, RecurringPurchaseAction.Resume, token)).ToHttp();

    private static async Task<IResult> SkipRecurringPurchase(Guid id, long revision, ChangeRecurringPurchaseHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, RecurringPurchaseAction.Skip, token)).ToHttp();

    private static async Task<IResult> DeleteRecurringPurchase(Guid id, long revision, ChangeRecurringPurchaseHandler handler, CancellationToken token) =>
        (await handler.HandleAsync(id, revision, RecurringPurchaseAction.Delete, token)).ToHttp();

}
