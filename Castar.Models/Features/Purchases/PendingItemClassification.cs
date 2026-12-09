namespace Castar.Backend.Features.Purchases;

public sealed record PendingItemClassification(Guid ItemId, string Name, bool HasHistory, Guid? CategoryId);
