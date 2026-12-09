namespace Castar.Backend.Features.Purchases;

public sealed record PendingPurchaseClassification(Guid PurchaseId, long Revision, string Merchant, IReadOnlyList<PendingItemClassification> Items, string? PurchaseName);
