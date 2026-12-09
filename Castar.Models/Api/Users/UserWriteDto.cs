namespace Castar.Api;

public sealed record UserWriteDto(long TelegramId, string Name, int Sex, byte[] ColorRaw, byte[]? ImageRaw)
{
    public bool? TelegramNotificationsEnabled
    {
        get; init;
    }
}
