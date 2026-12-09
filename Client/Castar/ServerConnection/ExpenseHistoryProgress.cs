using System;

namespace Castar.ServerConnection;

public sealed record ExpenseHistoryProgress(int Completed, int Total, TimeSpan? Remaining, bool Running, string? Message)
{
    public string? Kind
    {
        get; init;
    }
    public DateTime? StartUtc
    {
        get; init;
    }
    public DateTime? EndUtc
    {
        get; init;
    }
}
