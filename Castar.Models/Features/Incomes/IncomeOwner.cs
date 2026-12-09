namespace Castar.Backend.Features.Incomes;

public sealed record IncomeOwner(Guid Id, long TelegramId, string Name, int Sex, byte[] Color, bool TelegramNotificationsEnabled, bool HasAvatar);
