namespace Castar.Api;

public sealed record PurchaseCreateDto(Guid Id, PurchaseWriteDto Purchase, PurchaseItemWriteDto[] Items);
