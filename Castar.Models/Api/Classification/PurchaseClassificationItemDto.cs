namespace Castar.Api;

public sealed record PurchaseClassificationItemDto(Guid ItemId, string Name, bool HasHistory, Guid? CategoryId);
