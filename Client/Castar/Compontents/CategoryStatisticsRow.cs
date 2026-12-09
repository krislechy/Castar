using System;

namespace Castar.Compontents;

internal sealed record CategoryStatisticsRow(Guid Id, string Name, string? IconKey, decimal? Amount, bool HasOperations = true);
