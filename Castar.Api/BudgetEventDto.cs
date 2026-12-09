namespace Castar.Api;

public static class BudgetEvents
{
    public const string Path = "api/events";
    public const string Method = "BudgetChanged";
    public const string Ready = "BudgetReady";
    public const string AffectedFromHeader = "X-Castar-Budget-Affected-From";
    public const string Purchase = "purchase";
    public const string Income = "income";
}
