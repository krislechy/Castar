using System.Diagnostics.CodeAnalysis;

namespace Castar.Api;

public sealed record RecurringPurchaseZoneRule(int Id, string WindowsId, string IanaId)
{
    public bool TryResolve([NotNullWhen(true)] out TimeZoneInfo? zone) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(IanaId, out zone) ||
        TimeZoneInfo.TryFindSystemTimeZoneById(WindowsId, out zone);
}
