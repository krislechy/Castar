namespace Castar.Api;

public sealed record UserDto(Guid Id, long TelegramId, string Name, int Sex, byte[] ColorRaw, byte[]? ImageRaw)
{
    public bool? TelegramNotificationsEnabled
    {
        get; init;
    }
    public bool? HasAvatar
    {
        get; init;
    }
}
