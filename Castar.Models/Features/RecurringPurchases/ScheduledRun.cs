namespace Castar.Backend.Features.RecurringPurchases;

public sealed record ScheduledRun(Guid Id, DateTime Due, DateTime? RetryAfter, int RetryCount, long Revision)
{
    public DateTime ReadyAt => RetryAfter ?? Due;
}
