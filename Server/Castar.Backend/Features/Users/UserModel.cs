using Castar.Backend.Features.Shared;
using Castar.Api;
using Castar.Models.DataBase;
using static Castar.Backend.Features.Shared.ApiInput;

namespace Castar.Backend.Features.Users;

public static class UserModel
{
    public static FeatureResult? Validate(UserWriteDto input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 200)
        {
            return InvalidInput("Укажите имя пользователя длиной до 200 символов.");
        }

        if (input.Sex is not (0 or 1) || input.ColorRaw is not { Length: 4 })
        {
            return InvalidInput("Проверьте пол и цвет пользователя.");
        }

        return null;
    }

    public static async Task<bool> IsTelegramIdAssigned(
        long telegramId,
        UserQueries users,
        CancellationToken cancellationToken) => telegramId != 0 && await users.FindByTelegramIdAsync(telegramId, cancellationToken) is not null;
    public static FeatureResult DuplicateTelegramId() => FeatureResults.Conflict(title: "Telegram ID уже используется", detail: "Укажите идентификатор другого аккаунта или оставьте 0 для пользователя без Telegram.");
    public static void Apply(User user, UserWriteDto input)
    {
        user.TelegramId = input.TelegramId;
        user.Name = input.Name;
        user.Sex = input.Sex;
        user.ColorRaw = input.ColorRaw;
        user.ImageRaw = input.ImageRaw;
        if (input.TelegramNotificationsEnabled is { } notificationsEnabled)
        {
            user.TelegramNotificationsEnabled = notificationsEnabled;
        }
    }

    public static UserDto ToDto(User user) => new(user.Id, user.TelegramId, user.Name, user.Sex, user.ColorRaw, user.ImageRaw)
    {
        TelegramNotificationsEnabled = user.TelegramNotificationsEnabled,
        HasAvatar = user.ImageRaw is { Length: > 0 }
    };
}
